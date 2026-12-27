# Backend StockAI (.NET 9) — dùng cho Render (Docker) hoặc bất kỳ VPS nào có Docker.
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY StockAI.Api.csproj ./
RUN dotnet restore
COPY . ./
RUN dotnet publish -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:9.0
WORKDIR /app
# Dữ liệu múi giờ (Asia/Ho_Chi_Minh)
RUN apt-get update && apt-get install -y --no-install-recommends tzdata && rm -rf /var/lib/apt/lists/*
# Gói free 512 MB RAM: giới hạn heap 75% + GC workstation cho tiết kiệm bộ nhớ
ENV TZ=Asia/Ho_Chi_Minh \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false \
    ASPNETCORE_ENVIRONMENT=Production \
    PORT=8080 \
    DOTNET_GCHeapHardLimitPercent=0x4B \
    DOTNET_gcServer=0
COPY --from=build /app ./
EXPOSE 8080
ENTRYPOINT ["dotnet", "StockAI.Api.dll"]
