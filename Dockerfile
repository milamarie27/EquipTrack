# Stage 1: Build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build

WORKDIR /src

COPY ["EquipTrack.csproj", "./"]

RUN dotnet restore "EquipTrack.csproj"

COPY . .

RUN dotnet publish "EquipTrack.csproj" -c Release -o /app/publish /p:UseAppHost=false


# Stage 2: Run
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final

WORKDIR /app

ENV ASPNETCORE_HTTP_PORTS=8080

EXPOSE 8080

# Copy published files with correct ownership
COPY --chown=app:app --from=build /app/publish .

# Create writable account data directory
RUN mkdir -p /app/App_Data && chown app:app /app/App_Data

# Run as non-root user
USER app

ENTRYPOINT ["dotnet", "EquipTrack.dll"]
