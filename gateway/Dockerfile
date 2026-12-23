# Build and test in the SDK image, run on the slim ASP.NET runtime.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet test -c Release --nologo \
 && dotnet publish src/LabGateway -c Release -o /app --no-restore

# OpenSSL >= 3.5 offers X25519MLKEM768; Debian 12 (OpenSSL 3.0) does not.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine3.22
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER app
ENTRYPOINT ["dotnet", "LabGateway.dll"]
