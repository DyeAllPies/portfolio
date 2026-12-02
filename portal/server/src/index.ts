import { createApp } from "./app.js";
import { loadConfig } from "./config.js";
import { HttpGateway } from "./gateway.js";
import { seed } from "./seed.js";
import { MemoryStore } from "./store.js";

const config = loadConfig(process.env);
const store = new MemoryStore();
seed(store);
const app = createApp({ config, store, gateway: new HttpGateway(config.gatewayUrl) });
app.listen(config.port, () => {
  console.log(`portal api on :${config.port}`);
});
