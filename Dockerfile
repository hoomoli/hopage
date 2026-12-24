FROM node:22-alpine@sha256:c610fcdfb1d5b4740dd70c284ed3cb16bb857e0f7166196e36a5501df7a3aa32 AS client-build
WORKDIR /src/client

COPY client/package.json client/package-lock.json ./
RUN npm ci

COPY client/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:e1fc6e423f543119c406d24e2e687d67c569f18f04a37a8b0005d80ad0dcee80 AS server-build
WORKDIR /src

COPY server/Hopage.Api/Hopage.Api.csproj server/Hopage.Api/packages.lock.json server/Hopage.Api/
RUN dotnet restore server/Hopage.Api/Hopage.Api.csproj --locked-mode

COPY server/Hopage.Api/ server/Hopage.Api/
RUN dotnet publish server/Hopage.Api/Hopage.Api.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:207cc51496778557731c81ff670333d8ade4a4fec22768fd1be8e78474a84ecf AS runtime
WORKDIR /app

LABEL org.opencontainers.image.licenses="Apache-2.0"

ENV ASPNETCORE_HTTP_PORTS=8080
ENV DATABASE_PATH=/data/hopage.db
ENV LEGACY_SERVICES_PATH=/data/services.json
ENV DATA_PROTECTION_KEYS_PATH=/data/keys

EXPOSE 8080

RUN mkdir -p /data/keys \
    && chown -R "$APP_UID:$APP_UID" /data \
    && chmod 0700 /data /data/keys
COPY --from=server-build /app/publish .
COPY --from=client-build /src/client/dist ./wwwroot
COPY LICENSE THIRD_PARTY_NOTICES.md /licenses/hopage/
COPY licenses/ /licenses/hopage/licenses/

USER $APP_UID

# Use Bash's TCP support so the runtime image needs no extra curl or wget package.
HEALTHCHECK --interval=30s --timeout=3s --start-period=10s --retries=3 \
    CMD ["/usr/bin/bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /health HTTP/1.0\\r\\nHost: localhost\\r\\n\\r\\n' >&3 && read -r status <&3 && [[ \"$status\" == *\" 200 \"* ]]"]

ENTRYPOINT ["dotnet", "Hopage.Api.dll"]
