// Local stand-in for Google's OpenID Connect endpoints for the e2e stand (ADR-0033 §7): the browser and the real backend
// run the whole Google sign-in chain against it without a Google account. Never used outside Development: the backend
// accepts an http authority only with Auth:Google:RequireHttpsMetadata=false, which stops the host outside Development.
//
//   node e2e/support/fake-oidc-server.mjs            # FAKE_OIDC_PORT (5966), FAKE_OIDC_SUBJECT, FAKE_OIDC_CLIENT_ID/SECRET
//
// /authorize signs the user in at once (no form) and redirects back with a code. After POST /__deny-next the next
// authorization is answered like a user who pressed «Cancel» (error=access_denied).
import { createHash, createSign, generateKeyPairSync, randomBytes } from 'node:crypto';
import { createServer } from 'node:http';

const port = Number(process.env.FAKE_OIDC_PORT ?? 5966);
const issuer = `http://localhost:${port}`;
const subject = process.env.FAKE_OIDC_SUBJECT ?? 'e2e-owner-subject';
const clientId = process.env.FAKE_OIDC_CLIENT_ID ?? 'e2e-client';
const clientSecret = process.env.FAKE_OIDC_CLIENT_SECRET ?? 'e2e-secret';

const { privateKey, publicKey } = generateKeyPairSync('rsa', { modulusLength: 2048 });
const jwk = { ...publicKey.export({ format: 'jwk' }), kid: 'e2e-key', use: 'sig', alg: 'RS256' };
const grants = new Map();
let denyNext = false;

const b64url = (value) => Buffer.from(value).toString('base64url');

function idToken(claims) {
  const header = b64url(JSON.stringify({ alg: 'RS256', typ: 'JWT', kid: jwk.kid }));
  const payload = b64url(JSON.stringify(claims));
  const signature = createSign('RSA-SHA256').update(`${header}.${payload}`).sign(privateKey).toString('base64url');
  return `${header}.${payload}.${signature}`;
}

function json(response, status, body) {
  response.writeHead(status, { 'Content-Type': 'application/json' });
  response.end(JSON.stringify(body));
}

const server = createServer(async (request, response) => {
  const url = new URL(request.url, issuer);
  if (url.pathname === '/.well-known/openid-configuration') {
    return json(response, 200, {
      issuer,
      authorization_endpoint: `${issuer}/authorize`,
      token_endpoint: `${issuer}/token`,
      jwks_uri: `${issuer}/certs`,
      response_types_supported: ['code'],
      subject_types_supported: ['public'],
      id_token_signing_alg_values_supported: ['RS256'],
    });
  }
  if (url.pathname === '/certs') {
    return json(response, 200, { keys: [jwk] });
  }
  if (url.pathname === '/__deny-next' && request.method === 'POST') {
    denyNext = true;
    response.writeHead(204);
    return response.end();
  }
  if (url.pathname === '/authorize') {
    const params = url.searchParams;
    const back = new URL(params.get('redirect_uri'));
    back.searchParams.set('state', params.get('state') ?? '');
    if (denyNext) {
      denyNext = false;
      back.searchParams.set('error', 'access_denied');
    } else {
      const code = randomBytes(16).toString('base64url');
      grants.set(code, Object.fromEntries(params));
      back.searchParams.set('code', code);
    }
    response.writeHead(302, { Location: back.toString() });
    return response.end();
  }
  if (url.pathname === '/token' && request.method === 'POST') {
    let body = '';
    for await (const chunk of request) body += chunk;
    const form = new URLSearchParams(body);
    const grant = grants.get(form.get('code'));
    grants.delete(form.get('code'));
    const challenge = createHash('sha256').update(form.get('code_verifier') ?? '').digest('base64url');
    if (
      !grant ||
      form.get('client_id') !== clientId ||
      form.get('client_secret') !== clientSecret ||
      form.get('redirect_uri') !== grant.redirect_uri ||
      challenge !== grant.code_challenge
    ) {
      return json(response, 400, { error: 'invalid_grant' });
    }
    const now = Math.floor(Date.now() / 1000);
    return json(response, 200, {
      access_token: 'fake-access-token',
      token_type: 'Bearer',
      expires_in: 3599,
      id_token: idToken({
        iss: issuer,
        aud: clientId,
        sub: subject,
        email: 'owner@example.com',
        email_verified: true,
        nonce: grant.nonce,
        iat: now,
        exp: now + 300,
      }),
    });
  }
  response.writeHead(404);
  response.end();
});

server.listen(port, () => console.log(`fake OIDC provider on ${issuer} (subject ${subject})`));
