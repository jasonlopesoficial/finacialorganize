# syntax=docker/dockerfile:1
# Build multi-stage: SDK só no estágio de build; imagem final com runtime ASP.NET, usuário não root (docs/24-deployment.md).

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# 1) Restore em camada própria: só muda quando projetos/pacotes mudam.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/FinancialApp.Domain/FinancialApp.Domain.csproj src/FinancialApp.Domain/
COPY src/FinancialApp.Application/FinancialApp.Application.csproj src/FinancialApp.Application/
COPY src/FinancialApp.Infrastructure/FinancialApp.Infrastructure.csproj src/FinancialApp.Infrastructure/
COPY src/FinancialApp.Web/FinancialApp.Web.csproj src/FinancialApp.Web/
RUN dotnet restore src/FinancialApp.Web/FinancialApp.Web.csproj

# 2) Código e publish.
COPY .editorconfig ./
COPY src/ src/
# Sem --no-restore: o SDK só referencia os assets do framework (blazor.web.js) quando vê os arquivos .razor,
# que não existiam no restore acima (feito só com os .csproj para cache). O segundo restore é rápido (cache).
RUN dotnet publish src/FinancialApp.Web/FinancialApp.Web.csproj -c Release -o /app/publish /p:UseAppHost=false
# O pacote de temas do Syncfusion traz todos os temas (~280 MB). Mantém só a família fluent2 (claro, escuro, alto contraste).
RUN find /app/publish/wwwroot/_content/Syncfusion.Blazor.Themes -type f ! -name 'fluent2*' -delete
# Guarda contra regressão: sem o script do Blazor, nenhuma página interativa funciona.
RUN ls /app/publish/wwwroot/_framework/blazor.web*.js > /dev/null

# Migrações como passo separado do deploy (ADR-016): pacote executável do EF Core, nunca aplicado na subida da app.
FROM build AS migrations
COPY dotnet-tools.json ./
RUN dotnet tool restore \
 && dotnet ef migrations bundle -p src/FinancialApp.Infrastructure -s src/FinancialApp.Infrastructure -o /app/efbundle --force

# Imagem de migração: docker run --rm <imagem>:migrations --connection "<string de conexão>"
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS migrator
WORKDIR /app
COPY --from=migrations /app/efbundle .
USER $APP_UID
ENTRYPOINT ["./efbundle"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false
COPY --from=build /app/publish .
# Anexos (ADR-017): diretório do volume, criado com o dono certo para que o volume nomeado herde a permissão.
RUN mkdir -p /var/lib/financialapp/attachments && chown -R $APP_UID /var/lib/financialapp
ENV Attachments__RootPath=/var/lib/financialapp/attachments
# Usuário não root embutido nas imagens oficiais do .NET (APP_UID).
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "FinancialApp.Web.dll"]
