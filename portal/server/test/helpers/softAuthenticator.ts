// A software WebAuthn authenticator for tests: ES256, "none" attestation, no hardware.
// Synthetic keys, generated per instance. It answers the options the server hands out
// and is checked against the real @simplewebauthn/server verifiers.
import { createHash, generateKeyPairSync, randomBytes, sign, type KeyObject } from "node:crypto";
import { Encoder } from "cbor-x";

// plain CBOR maps, not cbor-x record structures
const { encode } = new Encoder({ useRecords: false, variableMapSize: true });

const b64u = (b: Buffer | Uint8Array) => Buffer.from(b).toString("base64url");
const sha256 = (b: Buffer | Uint8Array) => createHash("sha256").update(b).digest();

export class SoftAuthenticator {
  readonly credentialId = randomBytes(16);
  counter = 0;
  private readonly privateKey: KeyObject;
  private readonly cosePublicKey: Buffer;

  constructor(
    private readonly origin: string,
    private readonly rpId: string,
  ) {
    const { publicKey, privateKey } = generateKeyPairSync("ec", { namedCurve: "P-256" });
    this.privateKey = privateKey;
    const jwk = publicKey.export({ format: "jwk" });
    // COSE_Key: kty 2 (EC2), alg -7 (ES256), crv 1 (P-256), x, y
    // written by hand: cbor-x tags a Map, and the verifier wants a bare CBOR map
    this.cosePublicKey = Buffer.concat([
      Buffer.from([0xa5, 0x01, 0x02, 0x03, 0x26, 0x20, 0x01, 0x21, 0x58, 0x20]),
      Buffer.from(jwk.x!, "base64url"),
      Buffer.from([0x22, 0x58, 0x20]),
      Buffer.from(jwk.y!, "base64url"),
    ]);
  }

  private authData(withCredential: boolean): Buffer {
    const flags = 0x01 | 0x04 | (withCredential ? 0x40 : 0); // UP | UV | AT
    const head = Buffer.alloc(37);
    sha256(Buffer.from(this.rpId)).copy(head, 0);
    head[32] = flags;
    head.writeUInt32BE(this.counter, 33);
    if (!withCredential) return head;
    const len = Buffer.alloc(2);
    len.writeUInt16BE(this.credentialId.length);
    return Buffer.concat([head, Buffer.alloc(16), len, this.credentialId, this.cosePublicKey]);
  }

  private clientData(type: string, challenge: string): Buffer {
    return Buffer.from(JSON.stringify({ type, challenge, origin: this.origin, crossOrigin: false }));
  }

  /** Answers the options from generateRegistrationOptions. */
  register(options: { challenge: string }) {
    const attestationObject = Buffer.from(
      encode({ fmt: "none", attStmt: {}, authData: this.authData(true) }),
    );
    return {
      id: b64u(this.credentialId),
      rawId: b64u(this.credentialId),
      type: "public-key" as const,
      clientExtensionResults: {},
      response: {
        clientDataJSON: b64u(this.clientData("webauthn.create", options.challenge)),
        attestationObject: b64u(attestationObject),
        transports: ["internal" as const],
      },
    };
  }

  /** Answers the options from generateAuthenticationOptions. */
  authenticate(options: { challenge: string }, userHandle?: string) {
    this.counter += 1;
    const authData = this.authData(false);
    const clientDataJSON = this.clientData("webauthn.get", options.challenge);
    const signature = sign("sha256", Buffer.concat([authData, sha256(clientDataJSON)]), this.privateKey);
    return {
      id: b64u(this.credentialId),
      rawId: b64u(this.credentialId),
      type: "public-key" as const,
      clientExtensionResults: {},
      response: {
        clientDataJSON: b64u(clientDataJSON),
        authenticatorData: b64u(authData),
        signature: b64u(signature),
        ...(userHandle ? { userHandle } : {}),
      },
    };
  }
}
