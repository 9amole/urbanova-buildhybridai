# ==============================================================================
# Urbanova Frontend Multi-Stage Dockerfile (React 18 + Vite + Nginx)
# ==============================================================================

# Stage 1: Build production bundle
FROM node:22-alpine AS build
WORKDIR /app

# Copy dependency definitions for caching
COPY package.json package-lock.json ./
RUN npm ci

# Copy source code and run production Vite build
COPY . .
RUN npm run build

# Stage 2: Serve via Nginx
FROM nginx:alpine AS runtime

# Copy custom reverse-proxy and SPA Nginx configuration
COPY nginx.conf /etc/nginx/conf.d/default.conf

# Copy production bundle from Stage 1
COPY --from=build /app/dist /usr/share/nginx/html

EXPOSE 80

# Health check using built-in busybox wget
HEALTHCHECK --interval=15s --timeout=3s --start-period=5s --retries=3 \
  CMD wget --quiet --tries=1 --spider http://localhost:80/healthz || exit 1

CMD ["nginx", "-g", "daemon off;"]
