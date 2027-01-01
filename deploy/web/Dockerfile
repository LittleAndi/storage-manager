# The web app for the home lab. Build from the top folder: docker build -f deploy/web/Dockerfile .
FROM node:24.24.0-alpine@sha256:deb5d6677935319519001805859a80efb24b45a7e9e291f574809f3b938eba6f AS build
WORKDIR /source
COPY package.json package-lock.json ./
RUN npm ci
COPY index.html vite.config.ts tsconfig*.json ./
COPY public public
COPY src src
RUN VITE_BACKEND=homelab npm run build

FROM nginx/nginx-unprivileged:1.31.11-alpine@sha256:91ef99031c8597c197829080207d8c44cf057ec0f9bbd3b1bfe5824281b4900c
COPY deploy/web/nginx.conf /etc/nginx/conf.d/default.conf
COPY deploy/web/security-headers.conf /etc/nginx/security-headers.conf
COPY --from=build /source/dist /usr/share/nginx/html
