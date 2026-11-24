using System.Security.Claims;
using System.Net.Mail;
using AccessFlow.Contracts;
using AccessFlow.Domain;
using AccessFlow.Infrastructure.Identity;
using AccessFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AccessFlow.Api.Endpoints;

internal static class AuthEndpoints
{
    internal static void Map(WebApplication app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Authentication");

        auth.MapPost("/register", RegisterAsync);
        auth.MapPost("/login", LoginAsync);
        auth.MapPost("/logout", LogoutAsync).RequireAuthorization();
        auth.MapGet("/me", MeAsync).RequireAuthorization();
        auth.MapGet("/sessions", SessionsAsync).RequireAuthorization();
        auth.MapDelete("/sessions", RevokeOtherSessionsAsync).RequireAuthorization();
        auth.MapDelete("/sessions/{id:guid}", RevokeSessionAsync).RequireAuthorization();
        auth.MapPost("/forgot-password", ForgotPasswordAsync);
        auth.MapPost("/reset-password", ResetPasswordAsync);
    }

    private static async Task<IResult> RegisterAsync(
        RegisterRequest request,
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        AccessFlowDbContext db,
        HttpContext context)
    {
        if (string.IsNullOrWhiteSpace(request.FullName) || request.FullName.Trim().Length < 2)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["fullName"] = ["Enter your full name."] });
        }
        if (string.IsNullOrWhiteSpace(request.Email)
            || request.Email.Trim().Length > 180
            || !MailAddress.TryCreate(request.Email.Trim(), out _))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["email"] = ["Enter a valid email address."] });
        }
        if (string.IsNullOrEmpty(request.Password))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["password"] = ["Enter a password."] });
        }

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var user = new ApplicationUser
        {
            FullName = request.FullName.Trim(),
            UserName = normalizedEmail,
            Email = normalizedEmail,
            EmailConfirmed = true
        };
        var result = await userManager.CreateAsync(user, request.Password);
        if (!result.Succeeded)
        {
            return Results.ValidationProblem(ToErrors(result));
        }

        await userManager.AddToRoleAsync(user, "Patient");
        var clinic = await db.Clinics.OrderBy(x => x.Name).FirstAsync();
        db.Patients.Add(new PatientProfile
        {
            ClinicId = clinic.Id,
            UserId = user.Id,
            FullName = user.FullName,
            Email = user.Email!
        });
        await db.SaveChangesAsync();
        await signInManager.SignInAsync(user, isPersistent: false);
        await SessionManager.IssueAsync(context, db, user.Id, false);
        return Results.Created("/api/auth/me", await ApiMapping.ToResponseAsync(userManager, user));
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        AccessFlowDbContext db,
        HttpContext context)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
        {
            return Results.Problem(statusCode: 401, title: "Sign-in failed", detail: "Email or password is incorrect.");
        }
        var user = await userManager.FindByEmailAsync(request.Email.Trim());
        if (user is null)
        {
            return Results.Problem(statusCode: 401, title: "Sign-in failed", detail: "Email or password is incorrect.");
        }

        var result = await signInManager.PasswordSignInAsync(user, request.Password, request.RememberMe, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            return Results.Problem(statusCode: 423, title: "Account temporarily locked", detail: "Wait 15 minutes or reset your password.");
        }
        if (!result.Succeeded)
        {
            return Results.Problem(statusCode: 401, title: "Sign-in failed", detail: "Email or password is incorrect.");
        }

        await SessionManager.IssueAsync(context, db, user.Id, request.RememberMe);
        return Results.Ok(await ApiMapping.ToResponseAsync(userManager, user));
    }

    private static async Task<IResult> LogoutAsync(
        SignInManager<ApplicationUser> signInManager,
        AccessFlowDbContext db,
        HttpContext context)
    {
        await SessionManager.RevokeCurrentAsync(context, db);
        await signInManager.SignOutAsync();
        context.Response.Cookies.Delete("afsid");
        return Results.Ok(new MessageResponse("Signed out."));
    }

    private static async Task<IResult> MeAsync(ClaimsPrincipal principal, UserManager<ApplicationUser> userManager)
    {
        var user = await userManager.GetUserAsync(principal);
        return user is null ? Results.Unauthorized() : Results.Ok(await ApiMapping.ToResponseAsync(userManager, user));
    }

    private static async Task<IResult> SessionsAsync(ClaimsPrincipal principal, AccessFlowDbContext db, HttpContext context)
    {
        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var currentHash = context.Request.Cookies.TryGetValue("afsid", out var token) ? SessionManager.Hash(token) : string.Empty;
        var active = await db.UserSessions
            .Where(x => x.UserId == userId && x.RevokedAtUtc == null)
            .ToListAsync();
        var sessions = active
            .Where(x => x.ExpiresAtUtc > DateTimeOffset.UtcNow)
            .OrderByDescending(x => x.LastSeenAtUtc)
            .Select(x => new SessionResponse(x.Id, x.Device, DescribeNetwork(x.IpAddress), x.CreatedAtUtc, x.LastSeenAtUtc, x.TokenHash == currentHash))
            .ToList();
        return Results.Ok(sessions);
    }

    private static async Task<IResult> RevokeSessionAsync(
        Guid id,
        ClaimsPrincipal principal,
        AccessFlowDbContext db,
        HttpContext context,
        SignInManager<ApplicationUser> signInManager)
    {
        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var session = await db.UserSessions.SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId);
        if (session is null) return Results.NotFound();
        if (session.RevokedAtUtc is not null)
        {
            return Results.Ok(new MessageResponse("Session was already revoked."));
        }

        var currentHash = context.Request.Cookies.TryGetValue("afsid", out var token)
            ? SessionManager.Hash(token)
            : string.Empty;
        var isCurrent = session.TokenHash == currentHash;
        session.RevokedAtUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        if (isCurrent)
        {
            await signInManager.SignOutAsync();
            context.Response.Cookies.Delete("afsid");
            return Results.Ok(new MessageResponse("Current session revoked. You have been signed out."));
        }
        return Results.Ok(new MessageResponse("Session revoked."));
    }

    private static async Task<IResult> RevokeOtherSessionsAsync(ClaimsPrincipal principal, AccessFlowDbContext db, HttpContext context)
    {
        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var currentHash = context.Request.Cookies.TryGetValue("afsid", out var token)
            ? SessionManager.Hash(token)
            : string.Empty;
        var sessions = await db.UserSessions
            .Where(x => x.UserId == userId && x.RevokedAtUtc == null && x.TokenHash != currentHash)
            .ToListAsync();
        foreach (var session in sessions) session.RevokedAtUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        return Results.Ok(new MessageResponse(sessions.Count == 0
            ? "No other active sessions were found."
            : $"Revoked {sessions.Count} other active session{(sessions.Count == 1 ? string.Empty : "s")}."));
    }

    private static async Task<IResult> ForgotPasswordAsync(
        ForgotPasswordRequest request,
        UserManager<ApplicationUser> userManager,
        AccessFlowDbContext db)
    {
        var user = string.IsNullOrWhiteSpace(request.Email)
            ? null
            : await userManager.FindByEmailAsync(request.Email.Trim());
        if (user is not null)
        {
            var token = await userManager.GeneratePasswordResetTokenAsync(user);
            db.DemoEmails.Add(new DemoEmailMessage
            {
                Recipient = user.Email!,
                Subject = "Reset your AccessFlow password",
                Body = "Use the reset action in the local demo inbox. This token is single-use.",
                ActionToken = token
            });
            await db.SaveChangesAsync();
        }
        return Results.Ok(new MessageResponse("If an account exists, a password reset message has been created."));
    }

    private static async Task<IResult> ResetPasswordAsync(
        ResetPasswordRequest request,
        UserManager<ApplicationUser> userManager,
        AccessFlowDbContext db)
    {
        if (string.IsNullOrWhiteSpace(request.Email)
            || string.IsNullOrWhiteSpace(request.Token)
            || string.IsNullOrEmpty(request.NewPassword))
        {
            return Results.Problem(statusCode: 400, title: "Reset failed", detail: "The reset link is invalid or expired.");
        }
        var user = await userManager.FindByEmailAsync(request.Email.Trim());
        if (user is null)
        {
            return Results.Problem(statusCode: 400, title: "Reset failed", detail: "The reset link is invalid or expired.");
        }
        var result = await userManager.ResetPasswordAsync(user, request.Token, request.NewPassword);
        if (!result.Succeeded) return Results.ValidationProblem(ToErrors(result));

        var activeSessions = await db.UserSessions.Where(x => x.UserId == user.Id && x.RevokedAtUtc == null).ToListAsync();
        foreach (var session in activeSessions) session.RevokedAtUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        return Results.Ok(new MessageResponse("Password updated. All existing sessions were revoked; you can now sign in."));
    }

    private static string DescribeNetwork(string address)
    {
        if (address is "127.0.0.1" or "::1" or "local") return "Local device";
        var segments = address.Split('.');
        return segments.Length == 4 ? $"{segments[0]}.{segments[1]}.*.*" : "Private network";
    }

    private static Dictionary<string, string[]> ToErrors(IdentityResult result) => result.Errors
        .GroupBy(x => x.Code)
        .ToDictionary(x => x.Key, x => x.Select(error => error.Description).ToArray());
}
