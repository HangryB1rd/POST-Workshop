FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/Workshop.Api/Workshop.Api.csproj src/Workshop.Api/
RUN dotnet restore src/Workshop.Api/Workshop.Api.csproj
COPY src/Workshop.Api/ src/Workshop.Api/
RUN dotnet publish src/Workshop.Api/Workshop.Api.csproj -c Release --no-restore -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out .
ENV ASPNETCORE_HTTP_PORTS=8080
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Workshop.Api.dll"]
