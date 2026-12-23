# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY Directory.Build.props Directory.Packages.props global.json ./

FROM build AS platform-sources
COPY src/ ./src/
COPY modules/ ./modules/
COPY definitions/ ./definitions/

FROM node:22-bookworm-slim AS identity-web-build
WORKDIR /source
COPY src/IdentityPlane/Identity.Web/package*.json ./
RUN npm ci --no-audit --no-fund
COPY src/IdentityPlane/Identity.Web/ ./
RUN npm run build

FROM node:22-bookworm-slim AS control-web-build
WORKDIR /source
COPY src/ControlPlane.Web/package*.json ./
RUN npm ci --no-audit --no-fund
COPY src/ControlPlane.Web/angular.json src/ControlPlane.Web/tsconfig.app.json ./
COPY src/ControlPlane.Web/src/ ./src/
RUN npm run build

FROM nginxinc/nginx-unprivileged:1.28-alpine AS console
COPY deploy/console/default.conf /etc/nginx/conf.d/default.conf
COPY deploy/console/static-headers.conf /etc/nginx/static-headers.conf
COPY --from=control-web-build /source/dist/control-plane-web/ /usr/share/nginx/html/console/

# Retained for staged rollout and split-host rollback.
FROM platform-sources AS workflow-build
RUN dotnet restore src/ExecutionPlane/Workers/Execution.Workflow.Worker --locked-mode -m:1 --disable-parallel \
 && dotnet publish src/ExecutionPlane/Workers/Execution.Workflow.Worker -c Release --no-restore -m:1 -o /out/workflow

FROM platform-sources AS task-build
RUN dotnet restore src/ExecutionPlane/Workers/Execution.Task.Worker --locked-mode -m:1 --disable-parallel \
 && dotnet publish src/ExecutionPlane/Workers/Execution.Task.Worker -c Release --no-restore -m:1 -o /out/task

FROM platform-sources AS agent-build
RUN dotnet restore src/ExecutionPlane/Workers/Execution.Agent.Worker --locked-mode -m:1 --disable-parallel \
 && dotnet publish src/ExecutionPlane/Workers/Execution.Agent.Worker -c Release --no-restore -m:1 -o /out/agent

FROM platform-sources AS control-host-build
RUN dotnet restore src/ControlPlane/ControlPlane.Host --locked-mode -m:1 --disable-parallel \
 && dotnet publish src/ControlPlane/ControlPlane.Host -c Release --no-restore -m:1 -o /out/control-host

FROM platform-sources AS dispatch-build
RUN dotnet restore src/ExecutionPlane/Workers/DurableDispatch.Worker --locked-mode -m:1 --disable-parallel \
 && dotnet publish src/ExecutionPlane/Workers/DurableDispatch.Worker -c Release --no-restore -m:1 -o /out/dispatch

FROM build AS connector-build
COPY examples/OrderConnector.Api/ ./examples/OrderConnector.Api/
RUN dotnet restore examples/OrderConnector.Api --locked-mode -m:1 --disable-parallel \
 && dotnet publish examples/OrderConnector.Api -c Release --no-restore -m:1 -o /out/connector

FROM platform-sources AS platform-provisioning-build
COPY deploy/Platform.Provisioning/ ./deploy/Platform.Provisioning/
RUN dotnet restore deploy/Platform.Provisioning --locked-mode -m:1 --disable-parallel \
 && dotnet publish deploy/Platform.Provisioning -c Release --no-restore -m:1 -o /out/platform-provisioning

FROM build AS identity-build
COPY src/IdentityPlane/Identity.Api/ ./src/IdentityPlane/Identity.Api/
RUN dotnet restore src/IdentityPlane/Identity.Api --locked-mode -m:1 --disable-parallel \
 && dotnet publish src/IdentityPlane/Identity.Api -c Release --no-restore -m:1 -o /out/identity

FROM build AS erp-build
COPY examples/ERP.McpServer.Api/ ./examples/ERP.McpServer.Api/
RUN dotnet restore examples/ERP.McpServer.Api --locked-mode -m:1 --disable-parallel \
 && dotnet publish examples/ERP.McpServer.Api -c Release --no-restore -m:1 -o /out/erp

FROM build AS database-migrations-build
COPY src/BuildingBlocks/Domain/ ./src/BuildingBlocks/Domain/
COPY src/Persistence/Persistence.PostgreSql/ ./src/Persistence/Persistence.PostgreSql/
COPY src/Persistence/Database.Migrations/ ./src/Persistence/Database.Migrations/
RUN dotnet restore src/Persistence/Database.Migrations --locked-mode -m:1 --disable-parallel \
 && dotnet publish src/Persistence/Database.Migrations -c Release --no-restore -m:1 -o /out/database-migrations

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS workflow
WORKDIR /app
COPY --from=workflow-build /out/workflow .
USER $APP_UID
ENTRYPOINT ["dotnet","WionAgent.Execution.Workflow.Worker.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS task
WORKDIR /app
COPY --from=task-build /out/task .
USER $APP_UID
ENTRYPOINT ["dotnet","WionAgent.Execution.Task.Worker.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS agent
WORKDIR /app
COPY --from=agent-build /out/agent .
USER $APP_UID
ENTRYPOINT ["dotnet","WionAgent.Execution.Agent.Worker.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS control-host
WORKDIR /app
COPY --from=control-host-build /out/control-host .
USER $APP_UID
ENTRYPOINT ["dotnet","WionAgent.ControlPlane.Host.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS dispatch
WORKDIR /app
COPY --from=dispatch-build /out/dispatch .
USER $APP_UID
ENTRYPOINT ["dotnet","WionAgent.DurableDispatch.Worker.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS connector
WORKDIR /app
COPY --from=connector-build /out/connector .
USER $APP_UID
ENTRYPOINT ["dotnet","WionAgent.Examples.OrderConnector.Api.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS platform-provisioning
WORKDIR /app
COPY --from=platform-provisioning-build /out/platform-provisioning .
USER $APP_UID
ENTRYPOINT ["dotnet","WionAgent.Platform.Provisioning.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS identity-job
WORKDIR /app
COPY --from=identity-build /out/identity .
RUN mkdir -p /home/app/.dotnet && chown "$APP_UID" /home/app/.dotnet
ENV HOME=/home/app
USER $APP_UID
ENTRYPOINT ["dotnet","WionAgent.Identity.Api.dll"]

FROM identity-job AS identity
COPY --from=identity-web-build /source/dist/identity-web/ ./wwwroot/identity/

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS erp
WORKDIR /app
COPY --from=erp-build /out/erp .
USER $APP_UID
ENTRYPOINT ["dotnet","WionAgent.Examples.ERP.McpServer.Api.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS database-migrations
WORKDIR /app
COPY --from=database-migrations-build /out/database-migrations .
USER $APP_UID
ENTRYPOINT ["dotnet","WionAgent.Database.Migrations.dll"]
