# Demo image: PHP's built-in server through `artisan serve`, SQLite by default, MySQL when DB_CONNECTION=mysql.
# The build context is the repository root, not admin-panel/: the first stage builds
# rust-hl7/ to WebAssembly for the Send page's in-browser check, and that crate lives outside this folder.
#   docker build -f admin-panel/Dockerfile -t clinic-panel .
FROM rust:1.95-slim-bookworm AS wasm
RUN rustup target add wasm32-unknown-unknown \
 && cargo install wasm-pack --version 0.15.1 --locked
WORKDIR /src
COPY rust-hl7 ./rust-hl7
RUN wasm-pack build rust-hl7 --target web --release --out-dir /out/wasm --out-name hl7_validator

FROM composer:2 AS vendor
WORKDIR /app
COPY admin-panel/composer.json admin-panel/composer.lock ./
RUN composer install --no-dev --no-scripts --no-interaction --prefer-dist --no-autoloader
COPY admin-panel/ .
RUN composer dump-autoload --no-dev --optimize

FROM php:8.4-cli-alpine
RUN docker-php-ext-install pdo_mysql
WORKDIR /app
COPY --from=vendor /app /app
COPY --from=wasm /out/wasm/hl7_validator.js /out/wasm/hl7_validator_bg.wasm /app/public/wasm/
ENV APP_NAME="Clinic Results" APP_ENV=production APP_DEBUG=false LOG_CHANNEL=stderr \
    SESSION_DRIVER=file CACHE_STORE=file DB_CONNECTION=sqlite \
    GATEWAY_URL=http://gateway:8080 TURNAROUND_URL=http://ml:8100
RUN chown -R www-data:www-data storage bootstrap/cache
USER www-data
EXPOSE 8000
# A fresh APP_KEY per container unless one is given: sessions only need to outlive the container.
CMD ["sh", "-c", "export APP_KEY=${APP_KEY:-$(php artisan key:generate --show)}; if [ \"$DB_CONNECTION\" = mysql ]; then n=0; until php artisan migrate --force; do n=$((n+1)); [ \"$n\" -ge 30 ] && exit 1; sleep 2; done; fi; php artisan config:cache && php artisan view:cache && exec php artisan serve --host=0.0.0.0 --port=8000"]
