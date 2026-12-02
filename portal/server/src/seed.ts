import type { MemoryStore } from "./store.js";
import type { User } from "./types.js";

export function seedUsers(): User[] {
  return [
    { id: "u-alpha", username: "alpha", displayName: "Alpha Synthetic", role: "patient", patientId: "pat-SYNTHMRN-SYN000123" },
    { id: "u-beta", username: "beta", displayName: "Beta Synthetic", role: "patient", patientId: "pat-SYNTHMRN-SYN000456" },
    { id: "u-drsilva", username: "drsilva", displayName: "Dr. Silva (synthetic)", role: "clinician", patientId: null },
    { id: "u-admin", username: "admin", displayName: "Admin Synthetic", role: "admin", patientId: null },
  ];
}

export function seed(store: MemoryStore): void {
  for (const u of seedUsers()) store.users.set(u.id, u);
}

export function reseed(store: MemoryStore): void {
  store.reset();
  seed(store);
}
