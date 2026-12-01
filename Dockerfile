# RobotWin Studio's headless simulator and automation API in a container (Linux x64).
#
#   docker build -t robotwin-headless .
#   docker run --rm -p 5555:5555 robotwin-headless                       the API on port 5555; its token is on the ready line
#   docker run --rm robotwin-headless --run 2 --example car             a batch run, the JSON report on stdout
#   docker run --rm -v "$PWD:/work" robotwin-headless --run 5 --world /work/robot.rwworld
#   docker run --rm -v "$PWD:/work" robotwin-headless --experiment /work/sweep.json --out /work/results
#
# The tool runs self-contained on its own .NET; the files it reads and writes are the ones under /work.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish tools/RobotWin.Headless/RobotWin.Headless.csproj -c Release -r linux-x64 --self-contained true -o /out \
    && rm -f /out/*.pdb

FROM mcr.microsoft.com/dotnet/runtime-deps:10.0
COPY --from=build /out /app
RUN useradd --create-home --uid 10001 robotwin && mkdir -p /work && chown robotwin /work
USER robotwin
WORKDIR /work
EXPOSE 5555
ENTRYPOINT ["/app/RobotWin.Headless"]
# The API for clients outside the container: any address, a token on the ready line, files kept to /work.
CMD ["--api", "5555", "--host", "0.0.0.0", "--allow-remote", "--workdir", "/work"]
