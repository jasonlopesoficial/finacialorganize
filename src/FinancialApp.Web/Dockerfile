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
RUN dotnet publish src/FinancialApp.Web/FinancialApp.Web.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false
# O pacote de temas do Syncfusion traz todos os temas (~280 MB). Mantém só a família fluent2 (claro, escuro, alto contraste).
RUN find /app/publish/wwwroot/_content/Syncfusion.Blazor.Themes -type f ! -name 'fluent2*' -delete

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false
COPY --from=build /app/publish .
# Usuário não root embutido nas imagens oficiais do .NET (APP_UID).
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "FinancialApp.Web.dll"]
