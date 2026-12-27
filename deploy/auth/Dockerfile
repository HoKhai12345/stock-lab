# Microservice xác thực StockAI.Auth — chỉ chạy bản đã build sẵn trên máy (dotnet publish).
FROM mcr.microsoft.com/dotnet/aspnet:9.0
WORKDIR /app
RUN apt-get update && apt-get install -y --no-install-recommends tzdata && rm -rf /var/lib/apt/lists/*
ENV TZ=Asia/Ho_Chi_Minh \
    ASPNETCORE_ENVIRONMENT=Production \
    PORT=8080 \
    DOTNET_gcServer=0 \
    DOTNET_GCHeapHardLimit=0x6000000
COPY app/ ./
EXPOSE 8080
ENTRYPOINT ["dotnet", "StockAI.Auth.dll"]
