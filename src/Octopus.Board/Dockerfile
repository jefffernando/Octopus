FROM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
WORKDIR /source
COPY Octopus.Board.csproj ./
RUN dotnet restore Octopus.Board.csproj
COPY . .
RUN dotnet publish --no-restore -c Release -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble
USER root
COPY install-azure.sh /tmp/install-azure.sh
RUN sh /tmp/install-azure.sh
WORKDIR /app
COPY --from=build /out .
RUN mkdir /data && chown app:app /data && chmod 700 /data
USER app
ENV OCTOPUS_DATA=/data AZURE_CONFIG_DIR=/data/azure AZURE_EXTENSION_DIR=/opt/azure-extensions ASPNETCORE_HTTP_PORTS=8080
VOLUME ["/data"]
EXPOSE 8080
ENTRYPOINT ["dotnet","Octopus.Board.dll"]
