# Demo image: the portal client built once, then served by unprivileged nginx.
# /api is proxied to the portal API (compose service `portal-api`), so the browser
# sees one origin and passkeys bind to it.
FROM node:22-alpine AS build
WORKDIR /src
COPY package.json package-lock.json ./
RUN npm ci
COPY . .
RUN npm run build

FROM nginxinc/nginx-unprivileged:1.27-alpine
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /src/dist /usr/share/nginx/html
EXPOSE 8080
