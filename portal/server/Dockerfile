# Demo image: the portal API compiled once, then run with production dependencies only.
# The gateway is reached through GATEWAY_URL (compose service `gateway`).
FROM node:22-alpine AS build
WORKDIR /src
COPY package.json package-lock.json ./
RUN npm ci
COPY tsconfig.json ./
COPY src ./src
RUN npm run build && npm prune --omit=dev

FROM node:22-alpine
WORKDIR /app
ENV NODE_ENV=production
COPY --from=build /src/node_modules ./node_modules
COPY --from=build /src/dist ./dist
# package.json carries "type": "module", which node needs to run dist as ESM.
COPY --from=build /src/package.json ./package.json
USER node
EXPOSE 3000
CMD ["node", "dist/index.js"]
