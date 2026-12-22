# Build stage: full SDK. Project files are copied first so the restore layer is cached until a dependency changes.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY GenericTester.slnx ./
COPY Contracts/*.csproj Contracts/
COPY Instruments/*.csproj Instruments/
COPY SecsGem/*.csproj SecsGem/
COPY MesClient/*.csproj MesClient/
COPY Labels/*.csproj Labels/
COPY GenericTester/*.csproj GenericTester/
RUN dotnet restore GenericTester/GenericTester.csproj
COPY . .
RUN dotnet publish GenericTester/GenericTester.csproj -c Release -o /app --no-restore

# Run stage: runtime only, not root.
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
RUN mkdir /data && chown $APP_UID /data
USER $APP_UID
ENV ASPNETCORE_URLS=http://+:8080 \
    Station__DataDirectory=/data
EXPOSE 8080
ENTRYPOINT ["dotnet", "GenericTester.dll"]
