#!/usr/bin/env node
// Issue #167, ADR-0034: issues a new integration credential for the operator.
//
//   node backend/scripts/new-integration-credential.mjs <clientId> [index] [scopes] [expiresAt]
//   node backend/scripts/new-integration-credential.mjs chatgpt-read 0 wallet.read 2027-07-01T00:00:00Z
//
// Prints the token ONCE (give it to the client's secret storage, e.g. the ChatGPT Site runtime secret) and the
// environment variables for the stand (Railway → service → Variables). Writes nothing to disk and keeps nothing:
// the secret is not recoverable — a lost token is replaced by issuing a new one (rotation). Never commit the output.
import { createHash, randomBytes } from 'node:crypto';

const [clientId, index = '0', scopes = 'wallet.read', expiresAt] = process.argv.slice(2);
if (!clientId || !/^[A-Za-z0-9-]{1,64}$/.test(clientId)) {
  console.error('Usage: new-integration-credential.mjs <clientId: [A-Za-z0-9-]{1,64}> [index=0] [scopes=wallet.read] [expiresAt=+90d]');
  process.exit(1);
}

const allowedScopes = new Set(['wallet.read', 'wallet.write']);
const scopeList = scopes.split(',').map((s) => s.trim()).filter(Boolean);
if (scopeList.length === 0 || scopeList.some((s) => !allowedScopes.has(s))) {
  console.error('Scopes: wallet.read and/or wallet.write, comma-separated.');
  process.exit(1);
}

const expiry = expiresAt ? new Date(expiresAt) : new Date(Date.now() + 90 * 24 * 3600 * 1000);
if (Number.isNaN(expiry.getTime())) {
  console.error('expiresAt: an ISO-8601 date-time, e.g. 2027-07-01T00:00:00Z');
  process.exit(1);
}

const secret = randomBytes(32).toString('base64url');
const hash = createHash('sha256').update(secret, 'utf8').digest('hex');
const prefix = `Integrations__Clients__${index}__`;

console.log('Token (shown once, store it only in the client secret storage):');
console.log(`  lwi_${clientId}_${secret}`);
console.log('');
console.log('Railway variables of the stand:');
console.log('  Integrations__Enabled=true');
console.log(`  ${prefix}Id=${clientId}`);
console.log(`  ${prefix}Name=WalletChatGPT`);
console.log(`  ${prefix}SecretSha256=${hash}`);
scopeList.forEach((scope, i) => console.log(`  ${prefix}Scopes__${i}=${scope}`));
console.log(`  ${prefix}ExpiresAt=${expiry.toISOString()}`);
console.log(`  ${prefix}Enabled=true`);
