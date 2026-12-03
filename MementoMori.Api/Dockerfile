# One image = API + frontend (web/ is bundled into wwwroot at build time), one port
# docker build -t mementomori-helper -f MementoMori.Api/Dockerfile .

# Both build stages produce CPU-independent output, so run them on the build machine's own architecture (no QEMU emulation for multi-platform builds)
FROM --platform=$BUILDPLATFORM node:22-alpine AS web
WORKDIR /web
RUN corepack enable && corepack prepare pnpm@9.15.0 --activate
COPY web/package.json web/pnpm-lock.yaml ./
RUN pnpm install --frozen-lockfile
COPY web/ ./
# Empty VITE_API_URL = same address as the API (.env.production)
RUN pnpm exec tsc -b && pnpm exec vite build

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json ./
COPY MementoMori.Common/ MementoMori.Common/
COPY MementoMori.Ortega/ MementoMori.Ortega/
COPY MementoMori.Api/ MementoMori.Api/
COPY --from=web /web/dist MementoMori.Api/wwwroot/
RUN dotnet publish MementoMori.Api -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
COPY --from=build /app /app
# Data (sqlite, Master, image cache) uses relative paths, stored in the mounted /data
WORKDIR /data
ENV ASPNETCORE_CONTENTROOT=/app ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "/app/MementoMori.Api.dll"]
