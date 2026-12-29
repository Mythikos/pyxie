# Builds Pyxie for the machine start.sh or start.cmd runs on, so that machine needs only Git and Docker. The script copies the result out of the
# image and runs it on the machine itself: Pyxie keeps agents away from the machine it runs on, which it could not do from inside a container.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG RUNTIME
WORKDIR /src
COPY . .
RUN test -n "$RUNTIME" && dotnet publish src/Pyxie.Web/Pyxie.Web.csproj --configuration Release --runtime "$RUNTIME" --self-contained --output /app

FROM scratch
COPY --from=build /app /app
