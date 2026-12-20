# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY . .
RUN dotnet restore WionAgent.sln --locked-mode -m:1 --disable-parallel

FROM build AS erp-build
RUN dotnet publish examples/ERP.McpServer.Api -c Release --no-restore -m:1 -o /out/erp

FROM node:22-bookworm-slim AS identity-web-build
WORKDIR /source
COPY src/IdentityPlane/Identity.Web/package*.json ./
RUN npm ci --no-audit --no-fund
COPY src/IdentityPlane/Identity.Web/ ./
RUN npm run build

FROM node:22-bookworm-slim AS control-web-build
WORKDIR /source
COPY src/ControlPlane/ControlPlane.Web/package*.json ./
RUN npm ci --no-audit --no-fund
COPY src/ControlPlane/ControlPlane.Web/angular.json src/ControlPlane/ControlPlane.Web/tsconfig.app.json ./
COPY src/ControlPlane/ControlPlane.Web/src/ ./src/
RUN npm run build

FROM nginxinc/nginx-unprivileged:1.28-alpine AS console
COPY deploy/console/default.conf /etc/nginx/conf.d/default.conf
COPY deploy/console/static-headers.conf /etc/nginx/static-headers.conf
COPY --from=control-web-build /source/dist/control-plane-web/ /usr/share/nginx/html/console/

FROM build AS platform-build
RUN dotnet publish src/ExecutionPlane/Workers/Workflow.Worker -c Release --no-restore -m:1 -o /out/workflow \
 && dotnet publish src/ExecutionPlane/Workers/Agent.Worker -c Release --no-restore -m:1 -o /out/agent \
 && dotnet publish src/ExecutionPlane/Workers/Tool.Worker -c Release --no-restore -m:1 -o /out/tool \
 && dotnet publish src/ExecutionPlane/Workers/Activity.Worker -c Release --no-restore -m:1 -o /out/activity \
 && dotnet publish src/ControlPlane/ControlPlane.Api -c Release --no-restore -m:1 -o /out/control \
 && dotnet publish src/ExecutionPlane/Workers/DurableDispatch.Worker -c Release --no-restore -m:1 -o /out/dispatch \
 && dotnet publish src/ControlPlane/ControlPlane.Bootstrap -c Release --no-restore -m:1 -o /out/bootstrap \
 && dotnet publish examples/OrderConnector.Api -c Release --no-restore -m:1 -o /out/connector \
 && dotnet publish src/IdentityPlane/Identity.Api -c Release --no-restore -m:1 -o /out/identity

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS workflow
WORKDIR /app
COPY --from=platform-build /out/workflow .
USER $APP_UID
ENTRYPOINT ["dotnet","WionAgent.Workflow.Worker.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS agent
WORKDIR /app
COPY --from=platform-build /out/agent .
USER $APP_UID
ENTRYPOINT ["dotnet","WionAgent.Agent.Worker.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS tool
WORKDIR /app
COPY --from=platform-build /out/tool .
USER $APP_UID
ENTRYPOINT ["dotnet","WionAgent.Tool.Worker.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS activity
WORKDIR /app
COPY --from=platform-build /out/activity .
USER $APP_UID
ENTRYPOINT ["dotnet","WionAgent.Activity.Worker.dll"]


FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS control
WORKDIR /app
COPY --from=platform-build /out/control .
USER $APP_UID
ENTRYPOINT ["dotnet","WionAgent.ControlPlane.Api.dll"]


FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS dispatch
WORKDIR /app
COPY --from=platform-build /out/dispatch .
USER $APP_UID
ENTRYPOINT ["dotnet","WionAgent.DurableDispatch.Worker.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS connector
WORKDIR /app
COPY --from=platform-build /out/connector .
USER $APP_UID
ENTRYPOINT ["dotnet","WionAgent.Examples.OrderConnector.Api.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS bootstrap
WORKDIR /app
COPY --from=platform-build /out/bootstrap .
USER $APP_UID
ENTRYPOINT ["dotnet","WionAgent.ControlPlane.Bootstrap.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS identity
WORKDIR /app
COPY --from=platform-build /out/identity .
COPY --from=identity-web-build /source/dist/identity-web/ ./wwwroot/identity/
RUN mkdir -p /home/app/.dotnet && chown "$APP_UID" /home/app/.dotnet
ENV HOME=/home/app
USER $APP_UID
ENTRYPOINT ["dotnet","WionAgent.Identity.Api.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS erp
WORKDIR /app
COPY --from=erp-build /out/erp .
USER $APP_UID
ENTRYPOINT ["dotnet","WionAgent.Examples.ERP.McpServer.Api.dll"]
