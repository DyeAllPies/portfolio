FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine3.22 AS build
# Grpc.Tools ships a glibc protoc that does not run on Alpine: use the distribution's.
RUN apk add --no-cache protoc grpc-plugins
ENV PROTOBUF_PROTOC=/usr/bin/protoc GRPC_PROTOC_PLUGIN=/usr/bin/grpc_csharp_plugin
WORKDIR /src
COPY . .
RUN EDGE_REQUIRE_MLDSA=1 dotnet test -c Release --nologo \
 && dotnet publish EdgeAgent -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0-alpine3.22
RUN apk add --no-cache openssl \
 && adduser -D -u 10001 agent && mkdir /certs /drop /spool && chown agent /certs /drop /spool \
 && printf '#!/bin/sh\nexec dotnet /app/EdgeAgent.dll "$@"\n' > /usr/local/bin/edge-agent \
 && chmod 755 /usr/local/bin/edge-agent
COPY --from=build /app /app
USER agent
ENTRYPOINT ["edge-agent"]
