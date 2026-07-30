FROM node:24-alpine AS build
RUN corepack enable
WORKDIR /repo
COPY package.json pnpm-lock.yaml pnpm-workspace.yaml tsconfig.base.json ./
COPY apps/demo-store/package.json apps/demo-store/package.json
COPY packages/node-sdk/package.json packages/node-sdk/package.json
COPY packages/react-sdk/package.json packages/react-sdk/package.json
RUN pnpm install --frozen-lockfile --filter @switchyard/demo-store...
COPY apps/demo-store apps/demo-store
COPY packages/node-sdk packages/node-sdk
COPY packages/react-sdk packages/react-sdk
RUN pnpm --filter @switchyard/node build && pnpm --filter @switchyard/react build && pnpm --filter @switchyard/demo-store build

FROM node:24-alpine
ENV NODE_ENV=production PORT=3001 HOSTNAME=0.0.0.0 SWITCHYARD_API_URL=http://api:8080
WORKDIR /app
COPY --chown=node:node --from=build /repo/apps/demo-store/.next/standalone ./
COPY --chown=node:node --from=build /repo/apps/demo-store/.next/static ./apps/demo-store/.next/static
COPY --chown=node:node --from=build /repo/apps/demo-store/public ./apps/demo-store/public
EXPOSE 3001
USER node
CMD ["node", "apps/demo-store/server.js"]
