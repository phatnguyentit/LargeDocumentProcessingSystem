# Build context is ./src (see docker-compose.yml).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY PdfProcessing.Core/PdfProcessing.Core.csproj PdfProcessing.Core/
COPY PdfProcessing.Worker/PdfProcessing.Worker.csproj PdfProcessing.Worker/
RUN dotnet restore PdfProcessing.Worker/PdfProcessing.Worker.csproj
COPY PdfProcessing.Core/ PdfProcessing.Core/
COPY PdfProcessing.Worker/ PdfProcessing.Worker/
RUN dotnet publish PdfProcessing.Worker/PdfProcessing.Worker.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS final
# libvips (with poppler PDF + webp) is the streaming rasterizer/tiler (docs/04, docs/08).
# NetVips P/Invokes the system libvips.so.42 -- no NetVips.Native package needed.
RUN apt-get update && apt-get install -y --no-install-recommends \
        libvips-tools poppler-utils \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "PdfProcessing.Worker.dll"]
