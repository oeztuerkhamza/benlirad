# Benlirad - Public Homepage

Public website for Benlirad, serving the customer-facing storefront at `benlirad.de`.

## Tech Stack

- Angular 17 (Standalone Components)
- Signal-based state management
- Light, warm theme design system
- Multi-language support (DE/FR/TR)

## Development

```bash
# Install dependencies
npm install

# Start dev server (requires API running at localhost:5196)
npm start
# or
ng serve --open

# Build for production
npm run build -- --configuration production
```

## Deployment

This repo uses GitHub Actions for continuous deployment.

### Auto-Deploy

Push to `main` branch triggers:

1. Build Angular app
2. SCP to `/opt/Benlirad/homepage-dist/` on server
3. Reload nginx

### GitHub Secrets Required

| Secret           | Value           |
| ---------------- | --------------- |
| `SERVER_HOST`    | Netcup VPS IP   |
| `SERVER_USER`    | `root`          |
| `SERVER_SSH_KEY` | SSH private key |

### Manual Deploy

```bash
npm run build -- --configuration production
scp -r dist/benlirad.homepage/browser/* root@YOUR_SERVER:/opt/Benlirad/homepage-dist/
ssh root@YOUR_SERVER "docker exec benlirad-nginx nginx -s reload"
```

## Project Structure

```
src/
├── app/
│   ├── components/     # Shared components (navbar, footer, bike-card)
│   ├── pages/          # Route pages (home, showroom, about, contact, etc.)
│   ├── services/       # API, Translation, ShopInfo services
│   └── models/         # TypeScript interfaces
├── assets/             # Static assets (logo, images)
└── environments/       # Environment configs
```

## Related Repositories

- [Benlirad](https://github.com/YOUR_USERNAME/Benlirad) - API + Admin Panel
