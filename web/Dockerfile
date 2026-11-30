# syntax=docker/dockerfile:1
# IfcDelta web UI: static Vite build served by nginx, which also proxies /api and /hubs to the API.
#   docker build -t ifcdelta-web web

FROM node:22-alpine AS build
WORKDIR /web
COPY package.json package-lock.json ./
RUN npm ci
COPY . .
# Same origin as the API (nginx proxies it), so no VITE_API_URL is needed.
RUN npm run build

FROM nginx:1.29-alpine
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /web/dist /usr/share/nginx/html
EXPOSE 80
