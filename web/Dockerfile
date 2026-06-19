# Build the React app, then serve the static bundle with nginx.
# VITE_API_URL is baked in at build time (Vite reads web/.env); the browser then
# calls the API/tiles at those host-published ports (localhost:8080 / :4566).
FROM node:20-alpine AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci
COPY . .
RUN npm run build

FROM nginx:alpine AS final
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 80
