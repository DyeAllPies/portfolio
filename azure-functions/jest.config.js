/** Unit tests: no Functions host and no gateway needed. */
module.exports = {
  preset: "ts-jest",
  testEnvironment: "node",
  roots: ["<rootDir>/test/unit"],
  collectCoverageFrom: ["src/**/*.ts"],
};
