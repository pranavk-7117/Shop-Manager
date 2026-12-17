# Garment Manager API

FastAPI service for the separately deployed PostgreSQL database. It provides password login, 12-hour hashed bearer sessions, logout, idempotent event ingestion, mobile admin read views, and desktop-applied mobile inventory/product commands. Mobile reports net returned quantities/refunds, include exchange replacements, and ignore reversed returns. The mobile sales view includes an exact decimal `total_amount` string for currency display while preserving the event payload's integer minor-unit field. `GET /health` is process liveness only and does not test PostgreSQL readiness.

## Local development

From this directory, install `.[test]` and run:

```powershell
python -m pip install -e ".[test]"
python -m pytest
python -m compileall -q app tests tools
```

The standard suite uses isolated repositories. To run the opt-in HTTP integration test against a disposable PostgreSQL database, set `GARMENT_MANAGER_POSTGRES_TEST_URL`; that test installs the schema and exercises the actual FastAPI routes and PostgreSQL repository. A local integration pass does not verify a hosted service, public TLS, or the Windows desktop sender against production.

Build the wheel from the repository root with `tools\build-backend.cmd`. The schema SQL is packaged with the wheel.

## Product photo limits

Install the rebuilt wheel with its Pillow dependency. The API accepts one still JPEG, PNG or WebP up to 5,000,000 bytes and 16,777,216 pixels. It checks file structure and decodes pixels before contacting the vision provider. Resize oversized photos or retake unreadable ones. Manual entry remains available.

## Container image

The [tested Linux amd64 archive](../artifacts/GarmentManager-API-linux-amd64-20261213.tar) is for a Docker server. Keep it off the Windows 7 till. Check the [SHA-256 list](../artifacts/SHA256SUMS-20261213.txt) before loading. Run from the repository root with Docker Desktop or Docker Engine running Linux containers.

```powershell
docker load -i artifacts/GarmentManager-API-linux-amd64-20261213.tar
python backend/tools/check_container.py garment-manager-api:verify-20261213
```

The check needs postgres:16-alpine and creates a temporary internal network with no host ports. It applies the schema twice, simulates a trusted proxy inside the test container and verifies one synthetic sale after duplicate submission. Keep TRUST_PROXY_TLS disabled in production unless only your trusted HTTPS proxy can reach the API and it overwrites the forwarded protocol header.

If Docker cannot download Python packages, supply a directory containing all runtime and build wheels for Linux CPython 3.12, including setuptools, wheel and uvloop. With the base image cached, run from the repository root.

```powershell
docker build --network=none --build-context wheelhouse=.task-temp/gm-linux-wheels -t garment-manager-api:local ./backend
```

Build from this directory:

```powershell
docker build -t garment-manager-api:local .
```

The image runs as a non-root user and listens on port 8000. Supply `DATABASE_URL` through the deployment platform's secret store. The image deliberately does not apply schema changes or create an administrator at startup.

## Cloud setup

1. Provision PostgreSQL and configure `DATABASE_URL` in the API service environment.
2. Run `python -m app.init_cloud_db` once as a deployment/migration step to apply the checksummed initial schema.
3. Run `python -m app.create_cloud_admin` interactively to create the cloud admin and store ID. Preserve that store ID for shop-PC and mobile configuration.
4. Set `APP_ENV=production` and serve the API behind a trusted HTTPS endpoint. Set `TRUST_PROXY_TLS=true` only when a reverse proxy terminates TLS, removes any client-supplied `X-Forwarded-Proto`, and is the only network path to the app.
5. For image suggestions, configure `OPENAI_API_KEY` and `OPENAI_VISION_MODEL` as deployment secrets/settings. Without them, the API returns a clear unavailable response and manual entry remains available.

Never disable certificate verification in clients. The shop database remains authoritative for local sales, and its outbox retains each event until the API acknowledges it. Local disposable PostgreSQL HTTP integration has passed; hosted PostgreSQL provisioning, public HTTPS, live desktop sync, Android installation, and AI-provider operation remain unverified.
Set `SHOP_TIMEZONE` to the shop PC’s time zone using an IANA name. The default is `Asia/Kolkata`. The dashboard and reports use this zone for today and both date boundaries.

