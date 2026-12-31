/** Host test: runs against `docker compose up -d --build`. */
module.exports = {
  preset: "ts-jest",
  testEnvironment: "node",
  roots: ["<rootDir>/test/host"],
  testTimeout: 180000,
};
