FROM golang:1.27-alpine AS build
WORKDIR /src
COPY go.mod ./
COPY . .
RUN CGO_ENABLED=0 go vet ./... && CGO_ENABLED=0 go build -o /out/lab-sim ./cmd/lab-sim

FROM alpine:3.21
RUN adduser -D -u 10001 sim && mkdir /drop && chown sim /drop
COPY --from=build /out/lab-sim /usr/local/bin/lab-sim
USER sim
ENTRYPOINT ["lab-sim"]
