package dev.dyeallpies.labapi;

import static org.junit.jupiter.api.Assumptions.assumeTrue;

import org.testcontainers.DockerClientFactory;
import org.testcontainers.containers.PostgreSQLContainer;

/**
 * The PostgreSQL the integration tests run against: the database named by TEST_DATABASE_URL (with
 * TEST_DATABASE_USER and TEST_DATABASE_PASSWORD, default lab/lab), else a postgres:16-alpine Testcontainer.
 * With neither the tests are skipped, or fail when REQUIRE_DB_TESTS=1.
 */
final class TestDatabase {
    private static String url;
    private static String user;
    private static String password;
    private static PostgreSQLContainer<?> container;

    private TestDatabase() {
    }

    static synchronized void require() {
        if (url != null) {
            return;
        }
        String env = System.getenv("TEST_DATABASE_URL");
        if (env != null && !env.isBlank()) {
            url = env;
            user = orDefault(System.getenv("TEST_DATABASE_USER"), "lab");
            password = orDefault(System.getenv("TEST_DATABASE_PASSWORD"), "lab");
            return;
        }
        boolean docker;
        try {
            docker = DockerClientFactory.instance().isDockerAvailable();
        } catch (RuntimeException e) {
            docker = false;
        }
        if (docker) {
            container = new PostgreSQLContainer<>("postgres:16-alpine");
            container.start();
            url = container.getJdbcUrl();
            user = container.getUsername();
            password = container.getPassword();
            return;
        }
        if ("1".equals(System.getenv("REQUIRE_DB_TESTS"))) {
            throw new IllegalStateException(
                    "REQUIRE_DB_TESTS=1 but neither TEST_DATABASE_URL nor Docker is available");
        }
        assumeTrue(false, "no PostgreSQL: set TEST_DATABASE_URL or start Docker");
    }

    static String url() { return url; }
    static String user() { return user; }
    static String password() { return password; }

    private static String orDefault(String value, String fallback) {
        return value == null || value.isBlank() ? fallback : value;
    }
}
