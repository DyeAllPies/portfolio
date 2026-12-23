# Demo image: the Angular client built once, then served by unprivileged nginx.
# /fhir is proxied to the gateway (compose service `gateway`).
FROM node:22-alpine AS build
WORKDIR /src
COPY package.json package-lock.json ./
RUN npm ci
COPY . .
RUN npm run build

FROM nginxinc/nginx-unprivileged:1.27-alpine
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /src/dist/lab-angular/browser /usr/share/nginx/html
EXPOSE 8080
