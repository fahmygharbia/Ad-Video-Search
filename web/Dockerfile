# The screen: built by Node, served by nginx, with /api proxied to the API container so the browser
# sees one origin and the session cookie needs no CORS.
FROM node:22-alpine AS build
WORKDIR /src

COPY package.json package-lock.json ./
RUN npm ci --no-audit --no-fund

COPY . .
RUN npm run build

# The unprivileged image runs as uid 101 and listens on 8080, because a web server that starts as
# root to drop privileges is a finding, not a default to live with.
FROM nginxinc/nginx-unprivileged:1.29-alpine AS runtime
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /src/dist/web/browser /usr/share/nginx/html

# Named explicitly: the image already runs as this uid, and a scanner cannot tell that from the base
# name alone, so the statement is here for the reader and the check alike.
USER 101
EXPOSE 8080
