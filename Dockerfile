FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY src/DoctorSlot/*.csproj src/DoctorSlot/
RUN dotnet restore src/DoctorSlot
COPY src/ src/
RUN dotnet publish src/DoctorSlot -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
RUN mkdir /data && chown $APP_UID /data
ENV ConnectionStrings__Default="Data Source=/data/doctorslot.db"
VOLUME /data
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "DoctorSlot.dll"]
