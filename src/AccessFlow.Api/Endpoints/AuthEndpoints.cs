using System.Security.Claims;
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
            .Select(x => new SessionResponse(x.Id, x.Device, x.IpAddress, x.CreatedAtUtc, x.LastSeenAtUtc, x.TokenHash == currentHash))
            .ToList();
        return Results.Ok(sessions);
    }

    private static async Task<IResult> RevokeSessionAsync(Guid id, ClaimsPrincipal principal, AccessFlowDbContext db)
    {
        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var session = await db.UserSessions.SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId);
        if (session is null) return Results.NotFound();
        session.RevokedAtUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> ForgotPasswordAsync(
        ForgotPasswordRequest request,
        UserManager<ApplicationUser> userManager,
        AccessFlowDbContext db)
    {
        var user = await userManager.FindByEmailAsync(request.Email.Trim());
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

    private static async Task<IResult> ResetPasswordAsync(ResetPasswordRequest request, UserManager<ApplicationUser> userManager)
    {
        var user = await userManager.FindByEmailAsync(request.Email.Trim());
        if (user is null)
        {
            return Results.Problem(statusCode: 400, title: "Reset failed", detail: "The reset link is invalid or expired.");
        }
        var result = await userManager.ResetPasswordAsync(user, request.Token, request.NewPassword);
        return result.Succeeded
            ? Results.Ok(new MessageResponse("Password updated. You can now sign in."))
            : Results.ValidationProblem(ToErrors(result));
    }

    private static Dictionary<string, string[]> ToErrors(IdentityResult result) => result.Errors
        .GroupBy(x => x.Code)
        .ToDictionary(x => x.Key, x => x.Select(error => error.Description).ToArray());
}
