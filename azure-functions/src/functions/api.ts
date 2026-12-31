import { app } from "@azure/functions";
import { HttpGateway } from "../gateway";
import { healthHandler, summaryHandler, trendHandler } from "../handlers";

const gateway = new HttpGateway((process.env.GATEWAY_URL || "http://localhost:8080").replace(/\/+$/, ""));

app.http("health", { methods: ["GET"], authLevel: "anonymous", route: "health", handler: healthHandler(gateway) });
app.http("summary", {
  methods: ["GET"],
  authLevel: "anonymous",
  route: "patients/{patientId}/summary",
  handler: summaryHandler(gateway),
});
app.http("trend", {
  methods: ["GET"],
  authLevel: "anonymous",
  route: "patients/{patientId}/trends/{loinc}",
  handler: trendHandler(gateway),
});
