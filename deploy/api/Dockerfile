# Chỉ chạy bản đã build sẵn trên máy (dotnet publish), VPS không phải biên dịch.
FROM mcr.microsoft.com/dotnet/aspnet:9.0
WORKDIR /app
RUN apt-get update && apt-get install -y --no-install-recommends tzdata && rm -rf /var/lib/apt/lists/*
ENV TZ=Asia/Ho_Chi_Minh \
    ASPNETCORE_ENVIRONMENT=Production \
    PORT=8080 \
    DOTNET_gcServer=0
COPY app/ ./
EXPOSE 8080
ENTRYPOINT ["dotnet", "StockAI.Api.dll"]
