# Benlirad - Deployment Guide

## Architecture

```
┌─────────────────────────────────────────────────────────────┐
│                     NETCUP VPS                              │
│                                                             │
│  ┌─────────────────────────────────────────────────────┐   │
│  │                    NGINX                             │   │
│  │                  (Port 80, 443)                      │   │
│  └──────────┬──────────────────┬──────────────────┬────┘   │
│             │                  │                  │         │
│             ▼                  ▼                  ▼         │
│   benlirad.de   admin.benlirad.de     api.benlirad.de     │
│   (Static Homepage)      (Admin Panel)     (Public API)    │
│         │                      │                  │         │
│         ▼                      └──────┬──────────┘         │
│   /homepage-dist/                     │                     │
│                                       ▼                     │
│                              ┌─────────────────┐           │
│                              │  Benlirad API   │           │
│                              │   (Port 5000)   │           │
│                              │   + Admin SPA   │           │
│                              └────────┬────────┘           │
│                                       │                     │
│                                       ▼                     │
│                              ┌─────────────────┐           │
│                              │     SQLite      │           │
│                              │  /app/data/db   │           │
│                              └─────────────────┘           │
└─────────────────────────────────────────────────────────────┘
```

## Repositories

| Repository          | Content                            | CI/CD Trigger  |
| ------------------- | ---------------------------------- | -------------- |
| `Benlirad`          | API + Admin Panel + Deploy configs | Push to `main` |
| `Benlirad-homepage` | Public Homepage (Angular)          | Push to `main` |

---

## First-Time Server Setup

### 1. Prepare Server (Netcup VPS)

```bash
# SSH into your server
ssh root@152.53.138.135

# Download and run setup script
curl -sSL https://raw.githubusercontent.com/oeztuerkhamza/Benlirad/Benlirad-desktop/deploy/server-setup.sh | bash
```

### 2. Clone Main Repository

```bash
git clone -b Benlirad-desktop https://github.com/oeztuerkhamza/Benlirad.git /opt/Benlirad
cd /opt/Benlirad
```

### 3. Configure DNS (at your domain registrar)

Add these A records pointing to your server IP:

- `benlirad.de` → 152.53.138.135
- `www.benlirad.de` → 152.53.138.135
- `admin.benlirad.de` → 152.53.138.135
- `api.benlirad.de` → 152.53.138.135

### 4. Initial Start (HTTP only)

```bash
# Use the initial nginx config (no SSL yet)
cp nginx/nginx.conf.initial nginx/nginx.conf

# Start services
docker compose up -d --build

# Verify API is running
curl http://localhost:5000/api/settings
```

### 5. Setup SSL Certificates

```bash
cd /opt/Benlirad/deploy
chmod +x setup-ssl.sh
./setup-ssl.sh

# Restore HTTPS nginx config
cp nginx/nginx.conf.https nginx/nginx.conf
docker compose restart nginx
```

### 6. Deploy Homepage (First Time)

```bash
# Create homepage placeholder
mkdir -p /opt/Benlirad/homepage-dist
echo "<h1>Homepage coming soon</h1>" > /opt/Benlirad/homepage-dist/index.html

# Homepage will be deployed via GitHub Actions when you push to homepage repo
```

---

## GitHub Secrets Configuration

Add these secrets to **BOTH** repositories:

| Secret           | Value                |
| ---------------- | -------------------- |
| `SERVER_HOST`    | `152.53.138.135`     |
| `SERVER_USER`    | `root`               |
| `SERVER_SSH_KEY` | Your SSH private key |

### Generate SSH Key Pair

```bash
# On your local machine
ssh-keygen -t ed25519 -C "github-deploy" -f ~/.ssh/github-deploy

# Copy public key to server
ssh-copy-id -i ~/.ssh/github-deploy.pub root@152.53.138.135

# The contents of ~/.ssh/github-deploy is your SERVER_SSH_KEY secret
cat ~/.ssh/github-deploy
```

---

## Continuous Deployment

### Main App (API + Admin)

1. Make changes to `Benlirad` repo
2. Commit and push to `main` branch
3. GitHub Actions will:
   - SSH to server
   - `git pull origin main`
   - `docker compose up -d --build`

### Homepage

1. Make changes to `Benlirad-homepage` repo
2. Commit and push to `main` branch
3. GitHub Actions will:
   - Build Angular app
   - SCP files to `/opt/Benlirad/homepage-dist/`
   - Reload nginx

---

## Useful Commands

```bash
# View logs
docker compose logs -f

# View specific service logs
docker compose logs -f benlirad
docker compose logs -f nginx

# Restart all services
docker compose restart

# Rebuild and restart
docker compose up -d --build

# Stop everything
docker compose down

# Check disk usage
docker system df

# Clean unused images
docker image prune -f

# Access SQLite database
docker exec -it benlirad-app sqlite3 /app/data/Benlirad.db

# Backup database
docker cp benlirad-app:/app/data/Benlirad.db ./backup.db
```

---

## Troubleshooting

### SSL Certificate Issues

The certificate (Let's Encrypt) renews automatically through **two** layers:

1. **`.github/workflows/ssl.yml`** runs twice daily: it removes any stale certbot
   container, renews on the server, reloads nginx, *and* externally checks expiry —
   failing (and emailing) if any host is under 20 days or the TLS handshake fails,
   so you get early warning before an outage.
2. **nginx** reloads itself every 6h so a freshly renewed cert is actually
   served — nginx caches certs in memory at startup, so a renewal on disk does
   nothing until nginx reloads. (This reload gap was the cause of the June 2026
   expiry: the cert renewed but nginx kept serving the old one.)

Certbot runs **on demand** (the `certbot` compose profile), so it is not an
always-on loop — that loop used to hold the Let's Encrypt lock and hang
`docker compose run`.

Manual recovery if the cert is already expired or renewal is failing:

```bash
# Clear any stuck certbot container holding the lock
#   ("Another instance of Certbot is already running")
docker rm -f $(docker ps -aq --filter name=benlirad-certbot) 2>/dev/null || true

# Check certificate status
docker compose run --rm certbot certificates

# See WHY renewal fails (port 80 reachable? DNS correct? rate limited?)
docker compose run --rm certbot renew --dry-run -v

# Force renewal, then reload nginx
docker compose run --rm certbot renew --force-renewal
docker compose restart nginx

# Verify
curl -I https://benlirad.de
```

> Renewal uses the HTTP-01 webroot challenge, so **port 80 must be reachable
> from the internet** and DNS must point at this server. If `--dry-run` fails,
> fix that first — no amount of restarting will help until the challenge works.

### Homepage Not Updating

```bash
# Check if files exist
ls -la /opt/Benlirad/homepage-dist/

# Check nginx error logs
docker compose logs nginx | grep error
```

### API Not Responding

```bash
# Check container status
docker compose ps

# Check API logs
docker compose logs benlirad

# Restart API
docker compose restart benlirad
```
