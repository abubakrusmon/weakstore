# Сборка: docker build -t weakstore-api -f Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props ./
COPY src/ src/
RUN dotnet publish src/Shop.WebApi/Shop.WebApi.csproj -c Release -o /app /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# Всё, что должно переживать перезапуск (фото и ключи шифрования), лежит в /data — подключите том.
RUN mkdir -p /data && chown $APP_UID /data
ENV ASPNETCORE_URLS=http://+:8080 \
    Storage__ProductImagesPath=/data/products \
    Storage__DeliveryPhotosPath=/data/delivery-photos \
    Storage__AvatarsPath=/data/avatars \
    DataProtection__KeysPath=/data/keys
VOLUME /data
EXPOSE 8080
USER $APP_UID
HEALTHCHECK --interval=30s --timeout=5s --start-period=30s \
  CMD bash -c 'exec 3<>/dev/tcp/127.0.0.1/8080 && printf "GET /health/ready HTTP/1.0\r\nHost: localhost\r\n\r\n" >&3 && head -n1 <&3 | grep -q " 200 "'
ENTRYPOINT ["dotnet", "Shop.WebApi.dll"]
