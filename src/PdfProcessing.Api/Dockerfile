# Build context is ./src (see docker-compose.yml).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY PdfProcessing.Core/PdfProcessing.Core.csproj PdfProcessing.Core/
COPY PdfProcessing.Api/PdfProcessing.Api.csproj PdfProcessing.Api/
RUN dotnet restore PdfProcessing.Api/PdfProcessing.Api.csproj
COPY PdfProcessing.Core/ PdfProcessing.Core/
COPY PdfProcessing.Api/ PdfProcessing.Api/
RUN dotnet publish PdfProcessing.Api/PdfProcessing.Api.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app .
EXPOSE 8080
ENTRYPOINT ["dotnet", "PdfProcessing.Api.dll"]
