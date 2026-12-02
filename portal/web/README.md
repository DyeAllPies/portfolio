# portal/web

React + TypeScript client for the `portal/server` API: passkey sign-in and first-passkey enrolment, a consent screen, and a results view per role (patient, clinician, admin). It talks only to `/api`, never to the gateway. Every record shown is synthetic.

```
npm install
npm run dev        # http://localhost:5174, proxies /api to http://localhost:3000
npm test           # vitest + Testing Library, 90% coverage floor
npm run typecheck
npm run build      # writes dist/
```

Passkeys are bound to the origin, so for the dev server start the API with `RP_ORIGIN=http://localhost:5174`.

To serve the build from the API itself, build here and start the server with `WEB_DIST=../web/dist`.

Demo users: `alpha`, `beta` (patients), `drsilva` (clinician), `admin`. Each needs a first passkey, created from "Set up your first passkey" with the enrolment code configured on the server (see `portal/server/src/config.ts`).

A patient sees their own results, grants or revokes a clinician's access, reads the log of who looked at their data, and downloads it as JSON. A clinician sees only patients with an active consent and loses access the moment it is revoked. An admin reads the audit log.
