import { createServer, type RequestListener, type Server } from "node:http";
import type { AddressInfo } from "node:net";
import { GatewayError, HttpGateway } from "../../src/gateway";

const servers: Server[] = [];

async function serve(listener: RequestListener): Promise<string> {
  const server = createServer(listener);
  servers.push(server);
  await new Promise<void>((resolve) => server.listen(0, "127.0.0.1", resolve));
  return `http://127.0.0.1:${(server.address() as AddressInfo).port}`;
}

const answer = (status: number, body: string): Promise<string> =>
  serve((_req, res) => {
    res.writeHead(status, { "content-type": "application/fhir+json" });
    res.end(body);
  });

afterEach(async () => {
  for (const server of servers.splice(0)) {
    server.closeAllConnections();
    await new Promise((resolve) => server.close(resolve));
  }
});

const kindOf = async (gateway: HttpGateway): Promise<string> => {
  try {
    await gateway.observationsFor("p1");
    return "no error";
  } catch (e) {
    return e instanceof GatewayError ? e.kind : "other error";
  }
};

describe("gateway", () => {
  it("reads the entries of a bundle and encodes the patient id", async () => {
    let path = "";
    const url = await serve((req, res) => {
      path = req.url ?? "";
      res.end(JSON.stringify({ resourceType: "Bundle", entry: [{ resource: { id: "a" } }] }));
    });
    await expect(new HttpGateway(url).observationsFor("a&b")).resolves.toEqual([{ id: "a" }]);
    expect(path).toBe("/fhir/Observation?patient=a%26b");
  });

  it("reports a non-2xx answer as a bad response", async () => {
    const url = await answer(500, JSON.stringify({ resourceType: "Bundle" }));
    expect(await kindOf(new HttpGateway(url))).toBe("bad_response");
  });

  it("reports a body that is not JSON as a bad response", async () => {
    expect(await kindOf(new HttpGateway(await answer(200, "<html>")))).toBe("bad_response");
  });

  it("rejects JSON that is not a Bundle", async () => {
    const url = await answer(200, JSON.stringify({ resourceType: "OperationOutcome" }));
    expect(await kindOf(new HttpGateway(url))).toBe("bad_response");
  });

  it("rejects a Bundle whose entry is not an array", async () => {
    const url = await answer(200, JSON.stringify({ resourceType: "Bundle", entry: {} }));
    expect(await kindOf(new HttpGateway(url))).toBe("bad_response");
  });

  it("reports a body that stalls as unreachable", async () => {
    const url = await serve((_req, res) => {
      res.writeHead(200, { "content-type": "application/fhir+json" });
      res.write('{"resourceType":');
    });
    expect(await kindOf(new HttpGateway(url, 500))).toBe("unreachable");
  });

  it("is healthy only on a 2xx answer", async () => {
    await expect(new HttpGateway(await answer(200, "ok")).healthy()).resolves.toBe(true);
    await expect(new HttpGateway(await answer(503, "no")).healthy()).resolves.toBe(false);
  });
});
