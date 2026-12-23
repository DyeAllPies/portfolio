# Tests need a database, so the image build skips them: they run in CI (and locally) with `mvn verify`.
FROM maven:3.9-eclipse-temurin-21 AS build
WORKDIR /build
COPY pom.xml .
RUN mvn -B -q dependency:go-offline
COPY src ./src
RUN mvn -B -DskipTests package

FROM eclipse-temurin:21-jre
WORKDIR /app
COPY --from=build /build/target/lab-api-0.1.0.jar app.jar
RUN useradd --system --no-create-home --shell /usr/sbin/nologin app
USER app
EXPOSE 8080
ENTRYPOINT ["java", "-jar", "app.jar"]
