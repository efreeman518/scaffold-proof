# Hold the Node.js major at 26 until the owner releases the runtime hold.
FROM node:26.15.0-alpine@sha256:86e5f875d14818ce8131f24a3e8936c20694140045b8f03b645e60534852424e AS build
WORKDIR /src
RUN npm install --global npm@12.2.3
COPY src/UI/TaskFlow.React/package*.json ./
RUN npm ci
COPY src/UI/TaskFlow.React/ ./
RUN npm run build

FROM nginx/nginx-unprivileged:1.30.9-alpine@sha256:4d4a6da0f8f556d28219a23cf9560936a6c340575989adb5446e56847bf74829 AS runtime
USER root
COPY --from=build /src/dist/ /usr/share/nginx/html/
COPY deploy/compose/static/default.conf /etc/nginx/conf.d/default.conf
COPY deploy/compose/static/app-config.json.template /etc/nginx/templates/app-config.json.template
RUN install -d -o 101 -g 101 /var/cache/nginx/app-config
COPY --chown=101:101 deploy/compose/static/app-config.json.template /var/cache/nginx/app-config/app-config.json
ENV NGINX_ENVSUBST_OUTPUT_DIR=/var/cache/nginx/app-config
USER 101
