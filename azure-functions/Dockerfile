# The API compiled once, then run on the Azure Functions host image (v4, Node 22).
# The gateway is reached through GATEWAY_URL (compose service `gateway`).
FROM node:22-alpine AS build
WORKDIR /src
COPY package.json package-lock.json ./
RUN npm ci
COPY tsconfig.json ./
COPY src ./src
RUN npm run build && npm prune --omit=dev

FROM mcr.microsoft.com/azure-functions/node:4-node22
ENV AzureWebJobsScriptRoot=/app AzureFunctionsJobHost__Logging__Console__IsEnabled=true
COPY host.json package.json /app/
COPY --from=build /src/node_modules /app/node_modules
COPY --from=build /src/dist /app/dist
