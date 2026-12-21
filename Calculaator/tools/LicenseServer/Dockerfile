FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY publish/ .
ENV ASPNETCORE_HTTP_PORTS=8080 LICENSE_DATA=/data SMTP_PASSWORD_FILE=/run/secrets/smtp_password
EXPOSE 8080
ENTRYPOINT ["dotnet", "LicenseServer.dll"]
