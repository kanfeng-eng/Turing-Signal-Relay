# R4 HTTP host (M0/M1)

ASP.NET Core, one process. Legacy Razor pages and HTTP paths are kept as a compatibility adapter; the separate React client uses the same origin and the existing Identity schema, Data Protection application name, cookie path/name, CSRF and lockout policy. Configure a separate contest data directory for development: never point an R4 canary at live files.

Run from this directory with dotnet 10 and the restored locked dependencies: dotnet run --project Platform.csproj --urls http://127.0.0.1:5184. SQLite is the default and runs the legacy idempotent compatibility upgrade. PostgreSQL is opt-in with TSR_POSTGRES; the database must already have the verified r4-pg-1 importer marker. Existing keys must be mounted privately to preserve existing sessions; do not commit the keyring, database, result files or local production configuration.

- GET /api/session/csrf -> token. Before any POST add X-CSRF-TOKEN and include same-origin cookies. Refresh after login/logout. Legacy GET /api/csrf still requires sign-in.
- POST /api/session/login with username/password; GET /api/session returns username, teamId and isJudge; POST /api/session/logout returns 204. Authentication and authorization are account-derived.
- GET /api/lobby?q=&includeHidden=false&page=1: searches owned team's nonarchived version labels **before** paging, 25 per page. Hidden is personal; archived versions never enter the chooser. canSelect indicates ready status, not authorization to bypass later queue admission.
- GET /api/matches and GET /api/matches/{id}: legacy summary/details, plus rounds describing red/blue historical labels and authorized view/export URLs in detail. Existing game-side mapping drives both labels and server-side own downloads. The third game is reported only if present in the completed series. Links can still return unavailable if historical artifacts are missing. Other teams cannot retrieve private details; judges and same-team self-test retain existing rules.
- API does not deploy, start workers, or queue an evaluation on sign-in or read endpoints.

## M2/M3

- POST /api/team/create invokes the same teamless-player and transport rules as the old Team page.
- GET /api/me/ai-versions and its /{id}/archive, /restore, /hide, /show mutation routes report personal capability; the transaction revalidates the actual permissions and activity.
- GET /api/lobby/eligibility reports each active practice class and the one shared per-team cap; snapshots are advisory, not admission promises.
- Existing personal invitation routes preserve actor authorization and return the same match for the same accepted version. Known serialization/locking conflicts are retried at most twice with a new scoped context, then return 409.
- GET and POST /api/judge/reviews require the Judge role. The POST validates the CSRF token and delegates to the original review workflow. A disqualified decision affects the submission's team, not just the selected submission.
- Local synthetic runners: workflow-smoke.py and workflow-postgres-smoke.py. Neither targets production; the latter boots and stops a disposable PostgreSQL cluster and needs pg_ctl/psql/initdb binaries and the already-built migration and fixture projects.
