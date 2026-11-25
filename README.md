# AccessFlow

AccessFlow is an outpatient-clinic scheduling and access platform. It predicts appointment non-attendance, coordinates appropriate confirmation or rescheduling outreach, and recovers cancelled capacity through a consent-based waitlist.

The repository contains a working local vertical slice on the `codex/local-mvp` branch: ASP.NET Core, Identity cookie authentication, PostgreSQL, a React/TypeScript operations dashboard, explainable ML.NET risk scoring, session management, password recovery, and the cancellation-to-waitlist-to-rebooking workflow. Cloud deployment remains intentionally disabled until the local product is approved.

## Run locally

Prerequisites: .NET 10 SDK, Node.js 24+, and pnpm 11+. PostgreSQL 17 can be downloaded automatically by the launcher.

The recommended Windows workflow starts the complete stack as hidden background processes, waits for every dependency, and writes logs and PID files under the ignored `.tools` directory:

```powershell
.\tools\start-local.ps1
```

Use `.\tools\status-local.ps1` to verify all four service ports plus the background worker and `.\tools\stop-local.ps1` for a controlled shutdown. Pass `-NoBuild` to `start-local.ps1` when the solution is already built.

### Manual startup

Start PostgreSQL first. On Windows, the zero-install bootstrap downloads the official portable PostgreSQL binaries into the ignored `.tools` directory, initializes the local cluster, and creates the `accessflow` database:

```powershell
.\tools\bootstrap-postgres.ps1
```

Later sessions can use `.\tools\start-postgres.ps1` and `.\tools\stop-postgres.ps1`. If Docker is already installed, use this equivalent instead:

```powershell
docker compose --env-file .env.example -f infra/compose.postgres.yml up -d
```

Train the local synthetic-data models once (or whenever model code changes):

```powershell
dotnet run --project src/AccessFlow.ML.Training -- artifacts/models
```

The trainer evaluates ML.NET SDCA logistic regression and LightGBM candidates, selects the stronger precision-recall result, and writes both a versioned model artifact and metrics report. Generated artifacts are intentionally excluded from Git.

In the first terminal, start the dedicated inference service:

```powershell
dotnet run --project src/AccessFlow.ML.Inference --urls http://127.0.0.1:5200
```

In the second terminal, start the application API:

```powershell
dotnet run --project src/AccessFlow.Api --urls http://127.0.0.1:5100
```

In the third terminal, start the offer-expiry worker:

```powershell
dotnet run --project src/AccessFlow.Worker
```

In the fourth terminal, start the web interface:

```powershell
pnpm --dir src/accessflow-web install
pnpm --dir src/accessflow-web dev
```

Open `http://127.0.0.1:5173` and use the synthetic local administrator:

```text
admin@accessflow.local
AccessFlow!2026
```

Every seeded role uses the same local-only password, `AccessFlow!2026`:

| Account | Role | Experience |
| --- | --- | --- |
| `admin@accessflow.local` | Administrator + Scheduler | Complete operations workspace |
| `scheduler@accessflow.local` | Scheduler | Scheduling and waitlist workspace |
| `clinician@accessflow.local` | Clinician | Clinical operations workspace |
| `patient@accessflow.local` | Patient | Patient account landing page |

The administrator demo includes 2 locations, 5 providers, 5 visit types, 18 synthetic patients, 22 appointments across the full status lifecycle, 8 waitlist records, pending/accepted/declined slot offers, session history, and demo inbox messages. All names, email addresses, phone numbers, and appointments are fictional.

The API applies EF Core migrations and seeds PostgreSQL automatically at startup. The local connection uses port `54329`; override `ConnectionStrings__AccessFlow` when using another server. PostgreSQL stores timestamps as `timestamptz`, prediction factors as `jsonb`, and enforces non-overlapping provider schedules with a GiST exclusion constraint.

If the inference process is stopped, the API automatically falls back to the versioned deterministic logistic scorer. The model-insights screen exposes which path is active; scheduling never fails solely because ML is unavailable.

Run verification with:

```powershell
dotnet test AccessFlow.slnx -m:1
pnpm --dir src/accessflow-web run build
```

PostgreSQL must be running for the integration tests. Each test fixture creates and drops its own isolated database; set `ACCESSFLOW_TEST_POSTGRES` to override the default administrative connection. The single-node `-m:1` option avoids concurrent MSBuild worker restrictions in constrained Windows sandboxes; normal developer machines can omit it.

## Implemented local workflows

- Register a patient account; sign in and out with secure Identity cookies.
- Request and complete a password reset through the local demo inbox; success revokes existing sessions.
- Track active sessions, mask stored network details in the UI, and revoke one or all other devices.
- Review upcoming appointments, status, providers, and versioned risk predictions.
- Inspect human-readable factors behind each attendance-risk score.
- Create and reschedule appointments with immediate ML rescoring and database-enforced concurrency protection against overlapping provider times.
- Confirm a visit and immediately refresh its risk score.
- Check patients in, complete attended visits, and mark eligible past visits as no-shows.
- Add patients to the smart waitlist with visit, date-range, and provider preferences.
- Cancel a visit and transactionally offer the opening to the oldest eligible waitlist request.
- Accept or decline a time-limited offer, including expiry and double-booking safeguards.
- Use responsive staff views for overview, schedule, waitlist, and model monitoring.

## Product boundary

AccessFlow is a scheduling operations product, not an electronic health record, diagnostic tool, triage system, or medical device. It must never automatically cancel an appointment, decide clinical urgency, deny care, or generate medical advice.

The public portfolio deployment will use synthetic data only. It must not be described as HIPAA compliant and must not accept real patient health information.

## Plan index

- [Product plan](docs/PRODUCT_PLAN.md) — problem, users, scope, workflows, success metrics, and non-functional requirements.
- [Use cases and edge cases](docs/USE_CASES_AND_EDGE_CASES.md) — actor-by-actor behavior, state transitions, failure cases, and acceptance rules.
- [Architecture, ML, and free deployment](docs/ARCHITECTURE_ML_DEPLOYMENT.md) — solution structure, data model, APIs, security, models, MLOps, GitHub, and $0 demo hosting.
- [Delivery plan](docs/DELIVERY_PLAN.md) — implementation phases, backlog, validation gates, testing, definition of done, and risks.

## Agreed direction

- Backend: C# and ASP.NET Core on .NET 10 LTS.
- Frontend: React and TypeScript, served from the ASP.NET Core origin.
- Data: PostgreSQL 17 with Npgsql and Entity Framework Core in local, test, and deployment profiles.
- ML: ML.NET compares SDCA logistic regression and LightGBM, persists the selected artifact and evaluation metrics, and serves it through a dedicated inference process with a deterministic fallback.
- Local development: portable PostgreSQL or Docker Compose plus direct .NET and Vite processes; the API, worker, and integration tests share the same PostgreSQL behavior.
- Demo hosting: Azure Container Apps Consumption, Neon Postgres, GHCR, Brevo transactional email, and Cloudflare Turnstile free tiers.
- Repository: a separate public GitHub repository named `accessflow-clinic` unless renamed before repository creation.
- Delivery: trunk-based feature branches, pull requests, automated tests, CodeQL, dependency scanning, container scanning, and automated deployment from `main`.

## Free-demo constraints

The $0 architecture is intentionally a portfolio/demo profile:

- Synthetic patients and appointments only.
- One Azure Container App, scaling from zero to one replica.
- API/web container plus an ML inference sidecar.
- Scheduled worker as an Azure Container Apps Job.
- No real SMS; SMS is captured in a demo outbox. Transactional email is quota-limited.
- No uptime SLA; cold starts are expected.
- No custom domain is required; the Azure-generated HTTPS hostname is sufficient.
- No paid service is enabled automatically.
- A usage guard and kill switch are required because Azure budgets warn about spend but are not hard spending caps.

The production reference profile is documented separately and requires paid, contractually appropriate infrastructure before any real health data is processed.

## Success statement

The project is successful when a reviewer can register, authenticate, configure a synthetic clinic, book and manage appointments, join a waitlist, exercise the complete cancellation-to-rebooking workflow, inspect risk predictions with model/version metadata, and verify the entire system through public source code, tests, documentation, CI/CD, and a live synthetic demo.

