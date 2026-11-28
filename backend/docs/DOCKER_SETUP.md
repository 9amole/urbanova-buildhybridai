# Urbanova — Docker Containerization & Local Setup Guide

This guide details how to build, run, and maintain the Urbanova platform using Docker and Docker Compose.

---

## 1. Architecture & Service Topology

```
                  ┌─────────────────────────────────────┐
                  │          Browser / Client           │
                  └──────────────┬───────────────┬──────┘
                                 │ :3000         │ :5202
                                 ▼               ▼
                   ┌───────────────────┐   ┌──────────────┐
                   │  urbanova-frontend│   │   Swagger /  │
                   │  (Nginx + React)  │   │ Direct API   │
                   └─────────┬─────────┘   └───────┬──────┘
                             │ /api/*              │
                             └───────────┬─────────┘
                                         ▼
                               ┌───────────────────┐
                               │  urbanova-backend │
                               │ (ASP.NET Core 10) │
                               └─────────┬─────────┘
                                         │ TCP :1433
                                         ▼
                               ┌───────────────────┐
                               │ urbanova-sqlserver│
                               │(SQL Server 2022)  │
                               └───────────────────┘
```

The Docker environment runs three core services inside an isolated bridge network (`urbanova-network`):

1. **`urbanova-sqlserver`**: Microsoft SQL Server 2022 Developer edition with persistent volume `urbanova-sqlserver-data`.
2. **`urbanova-backend`**: Multi-stage ASP.NET Core 10 Web API with health probes, persistent engineering uploads volume `urbanova-uploads-data`, and verification mail drop volume `urbanova-mail-data`.
3. **`urbanova-frontend`**: Multi-stage Node 22 build served via Nginx Alpine with SPA routing and reverse-proxy for `/api/` and `/swagger/`.
4. **`urbanova-migrator`** *(On-Demand / Tools profile)*: Runs Entity Framework Core migrations safely without altering application code or auto-migrating on web startup.

---

## 2. Prerequisites

- **Docker Desktop** (Windows / macOS) or **Docker Engine 24+ with Docker Compose v2** (Linux).
- Host memory allocation: At least 4 GB RAM recommended (SQL Server 2022 requires 2 GB minimum).

---

## 3. Environment & Secrets Configuration

All sensitive secrets, database passwords, and port configurations are driven by environment variables:

1. Copy the template `.env.example` to `.env`:
   ```bash
   cp .env.example .env
   ```

2. Review the parameters in `.env`:

| Variable | Description | Default in `.env.example` |
|---|---|---|
| `SQL_SERVER_PASSWORD` | System Administrator (`sa`) password for SQL Server | `YourStrong@Passw0rd` |
| `SQL_SERVER_PORT` | Host port mapped to SQL Server | `14333` (avoids local 1433 port collision) |
| `BACKEND_PORT` | Host port for direct backend API access | `5202` |
| `FRONTEND_PORT` | Host port for frontend web application | `3000` |
| `ASPNETCORE_ENVIRONMENT` | Runtime environment (`Development` / `Production`) | `Development` |
| `JWT_KEY` | HMAC-SHA256 signing key (min 256-bit / 32 characters) | Secure random key |
| `EMAIL_OTP_HASH_KEY` | HMAC-SHA256 pepper for 6-digit OTP codes | Secure random key |

> [!IMPORTANT]
> The `.env` file is git-ignored and should never be committed to source control.

---

## 4. Starting the Application

### Step 1: Start the SQL Server Database
```bash
docker compose up -d sqlserver
```
Wait a few seconds until the SQL Server container reports `healthy`:
```bash
docker compose ps
```

### Step 2: Apply EF Core Migrations Safely
Run the on-demand migration service to apply all existing schema migrations to `Urbanova_Dev`:
```bash
docker compose run --rm migrator
```

### Step 3: Start the Backend and Frontend Services
```bash
docker compose up -d
```

### Step 4: Verify Running Services
```bash
docker compose ps
```
All three services (`urbanova-sqlserver`, `urbanova-backend`, and `urbanova-frontend`) should display `Up (healthy)`.

---

## 5. Local Access & Verification

| Service | URL | Notes |
|---|---|---|
| **Frontend Application** | [http://localhost:3000](http://localhost:3000) | Main UI (Landing, Workspace, Auth) |
| **Backend Swagger UI** | [http://localhost:5202/swagger](http://localhost:5202/swagger) | Interactive API documentation |
| **Backend Health Check** | [http://localhost:5202/health/ready](http://localhost:5202/health/ready) | Database connection & readiness |
| **Frontend Health Check** | [http://localhost:3000/healthz](http://localhost:3000/healthz) | Nginx liveness probe |

### Inspecting Email Verification OTPs
In `Development` mode, email delivery uses `FileDrop` (written to `/app/AppData/mail`).
To inspect verification emails and retrieve OTP codes sent during registration:
```bash
# List generated emails
docker compose exec backend ls -la /app/AppData/mail

# View content of the latest email
docker compose exec backend cat /app/AppData/mail/<email_file>.eml
```

---

## 6. Maintenance & Management

### Viewing Container Logs
```bash
# Follow logs for all services
docker compose logs -f

# Follow logs for the backend API
docker compose logs -f backend

# Follow logs for SQL Server
docker compose logs -f sqlserver
```

### Stopping Containers
```bash
# Stop containers without deleting data
docker compose stop

# Stop and remove containers and network (preserves volumes)
docker compose down
```

### Managing Persistent Data
All data is stored in named Docker volumes:
- `urbanova-sqlserver-data`: SQL Server `.mdf` and `.ldf` files.
- `urbanova-uploads-data`: Uploaded CAD (`.dxf`, `.dwg`) and GeoJSON drawings.
- `urbanova-mail-data`: Generated email files.

To wipe all data and start completely fresh:
```bash
docker compose down -v
```

---

## 7. Troubleshooting

### Port Collision (Error: `bind: address already in use`)
- If port `14333`, `5202`, or `3000` is already in use by another local process, edit `.env` and assign an alternative port (e.g., `SQL_SERVER_PORT=14334` or `FRONTEND_PORT=3001`).

### SQL Server Health Check Fails
- Ensure your host machine has allocated at least 2 GB of memory to Docker.
- Check the SQL Server error log: `docker compose logs sqlserver`.

### Backend Cannot Connect to SQL Server
- The backend relies on service-name DNS resolution (`sqlserver:1433`). Confirm that the internal network `urbanova-network` is healthy:
  ```bash
  docker compose exec backend curl -v http://localhost:8080/health/ready
  ```
