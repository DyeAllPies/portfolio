FROM golang:1.26-alpine AS build
WORKDIR /src
COPY go.mod go.sum ./
RUN go mod download
COPY . .
RUN CGO_ENABLED=0 go vet ./... && CGO_ENABLED=0 go build -o /out/edge-agent ./cmd/edge-agent

FROM alpine:3.21
RUN adduser -D -u 10001 agent && mkdir /certs /drop /spool && chown agent /certs /drop /spool
COPY --from=build /out/edge-agent /usr/local/bin/edge-agent
USER agent
ENTRYPOINT ["edge-agent"]
