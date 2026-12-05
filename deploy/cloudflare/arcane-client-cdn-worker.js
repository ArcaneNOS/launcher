// Source of the arcane-client-cdn Cloudflare Worker serving cdn.arcanegn.com.
// This file is the version-controlled copy; deploy it with:
//   curl -X PUT "https://api.cloudflare.com/client/v4/accounts/<ACCOUNT_ID>/workers/scripts/arcane-client-cdn" //     -H "Authorization: Bearer <API_TOKEN>" //     -F 'metadata={"body_part":"script","keep_bindings":["secret_text"]};type=application/json' //     -F 'script=@deploy/cloudflare/arcane-client-cdn-worker.js;type=application/javascript'
// keep_bindings preserves the B2_ACCESS_KEY_ID / B2_SECRET_ACCESS_KEY secret bindings.
// A zone WAF rule ("arcane_cdn_block_cache_bypass") blocks every cdn.arcanegn.com query
// string except ones starting with "v=" - keep it in sync with the version param below.

const BUCKET = "Arcane-Client";
const PREFIX = "client";
const REGION = "eu-central-003";
const SERVICE = "s3";
const ORIGIN_HOST = "s3.eu-central-003.backblazeb2.com";
const ORIGIN_BASE = `https://${ORIGIN_HOST}`;
const CACHE_SECONDS = 31536000;
// Legacy launchers did not always append ?v=<manifest hash> for file downloads.
// Keep their unversioned requests on a deploy-scoped cache key so an immutable
// edge entry from a previous manifest cannot be served with the new manifest.
const LEGACY_UNVERSIONED_VERSION = "legacy-20260723-renegade-bc49c7b1";
// The manifest changes on every publish, so it only gets a short edge TTL: players may see a
// manifest up to a minute stale, but the edge absorbs the read traffic instead of B2.
const MANIFEST_CACHE_SECONDS = 60;
const ROOT_KEYS = new Set(["launch-week-improvements.webp"]);

addEventListener("fetch", event => {
  event.respondWith(handleRequest(event));
});

async function handleRequest(event) {
  const request = event.request;
  const url = new URL(request.url);

  if (request.method === "OPTIONS") {
    return new Response(null, { status: 204, headers: corsHeaders() });
  }

  if (request.method !== "GET" && request.method !== "HEAD") {
    return new Response("Method not allowed", { status: 405, headers: corsHeaders() });
  }

  const key = normalizeKey(url.pathname);
  if (!key) {
    return new Response("Arcane client CDN", { status: 200, headers: corsHeaders({ "Cache-Control": "no-store" }) });
  }

  const rangeHeader = request.headers.get("Range");
  const hasRange = rangeHeader !== null;
  const isManifest = isManifestKey(key);
  // Content version supplied by the launcher (the manifest file hash). It rides along to the
  // B2 subrequest URL (B2 ignores unknown query params) so every content revision gets its
  // own edge-cache entry; without it, long-TTL caching would serve stale bytes after a
  // client update publishes new content at the same path.
  const version = isManifest ? "" : url.searchParams.get("v") || LEGACY_UNVERSIONED_VERSION;
  // The worker-level cache only holds full-body 200 responses; ranged requests and the
  // short-lived manifest are served through the subrequest edge cache instead.
  const useWorkerCache = !isManifest && !hasRange;
  const cache = caches.default;
  const cacheKey = new Request(`${url.origin}/${key}${version ? `?v=${encodeURIComponent(version)}` : ""}`, { method: "GET" });

  if (useWorkerCache) {
    const cached = await cache.match(cacheKey);
    if (cached) {
      return withHeaders(cached, { "X-Arcane-Cache": "HIT" }, request.method, key);
    }
  }

  const originMethod = hasRange ? request.method : "GET";
  const cacheTtl = isManifest ? MANIFEST_CACHE_SECONDS : CACHE_SECONDS;

  let originResponse;
  try {
    originResponse = await fetchFromB2(originMethod, key, rangeHeader, version, cacheTtl);
    // The manifest is small and critical (every launch reads it); absorb one transient B2
    // failure here instead of surfacing it to the launcher.
    if (isManifest && originResponse.status >= 500) {
      originResponse = await fetchFromB2(originMethod, key, rangeHeader, version, cacheTtl);
    }
  } catch (err) {
    try {
      originResponse = await fetchFromB2(originMethod, key, rangeHeader, version, cacheTtl);
    } catch (retryErr) {
      // A thrown fetch used to escape as an exception page (error 1101); return a typed 502
      // instead so the launcher's transient-status retry logic can handle it.
      return new Response("CDN origin fetch failed", {
        status: 502,
        headers: corsHeaders({ "Cache-Control": "no-store", "Retry-After": "2" }),
      });
    }
  }

  const edgeStatus = originResponse.headers.get("cf-cache-status") || "NONE";

  // The edge cache serves ranges by slicing an already-cached full object, but it never
  // populates itself from a ranged fetch. Versioned chunk downloads therefore prime the full
  // object in the background on the first chunk (offset 0): one full B2 read per colo per
  // content revision, and every later chunk request is answered from the edge. Only versioned
  // requests prime — without a version key a year-long cache would go stale on update.
  if (hasRange && version && edgeStatus !== "HIT" && /^bytes=0-/.test(rangeHeader) && originResponse.ok) {
    // The marker is keyed by path (not version) so spoofed ?v= values cannot turn 1-byte
    // ranged requests into repeated full-object pulls from B2; at most one prime per file
    // per colo per 5 minutes.
    const primeMarker = new Request(`${url.origin}/__arcane-primed/${key}`, { method: "GET" });
    event.waitUntil((async () => {
      if (await cache.match(primeMarker)) return;
      await cache.put(primeMarker, new Response("1", { headers: { "Cache-Control": "public, max-age=300" } }));
      await primeFullObject(key, version, cacheTtl);
    })());
  }

  const noClientCache = isManifest || hasRange;
  const response = cacheableResponse(originResponse, noClientCache, key);

  if (useWorkerCache && response.status === 200) {
    event.waitUntil(cache.put(cacheKey, response.clone()));
  }

  const cacheState = hasRange ? "RANGE-EDGE" : isManifest ? "MANIFEST-EDGE" : "MISS";
  return withHeaders(
    response,
    { "X-Arcane-Cache": cacheState, "X-Arcane-B2-Cache": edgeStatus },
    request.method,
    key);
}

async function primeFullObject(key, version, cacheTtl) {
  try {
    const response = await fetchFromB2("GET", key, null, version, cacheTtl);
    if (!response.body) return;
    if (!response.ok) {
      await response.body.cancel();
      return;
    }
    // The body must be consumed for the edge cache fill to complete; stream and discard so
    // the isolate never buffers the file.
    const reader = response.body.getReader();
    for (;;) {
      const { done } = await reader.read();
      if (done) break;
    }
  } catch (err) {
    // Priming is best-effort; ranged requests fall through to B2 until a later prime lands.
  }
}

function normalizeKey(pathname) {
  let path = decodeURIComponent(pathname).replace(/^\/+/, "");
  if (!path) return "";

  const lower = path.toLowerCase();
  const b2Prefix = `file/${BUCKET}/${PREFIX}/`;
  const s3BucketPrefix = `${BUCKET}/`;
  const clientPrefix = `${PREFIX}/`;

  if (lower.startsWith(b2Prefix.toLowerCase())) {
    path = path.slice(b2Prefix.length);
  } else if (lower.startsWith(s3BucketPrefix.toLowerCase())) {
    path = path.slice(s3BucketPrefix.length);
    if (path.toLowerCase().startsWith(clientPrefix.toLowerCase())) {
      path = path.slice(clientPrefix.length);
    }
  } else if (lower.startsWith(clientPrefix.toLowerCase())) {
    path = path.slice(clientPrefix.length);
  }

  path = path.split("/").filter(Boolean).join("/");
  if (!path || path.includes("..")) return "";
  if (ROOT_KEYS.has(path.toLowerCase())) return path;
  return `${PREFIX}/${path}`;
}

function isManifestKey(key) {
  const normalized = key.toLowerCase();
  return normalized === "manifest.json" ||
    normalized === `${PREFIX}/manifest.json` ||
    normalized === `${PREFIX}/launcher/releases/latest.json` ||
    normalized === `${PREFIX}/launcher/releases/releases.win.json` ||
    normalized === `${PREFIX}/launcher/releases/assets.win.json` ||
    normalized === `${PREFIX}/launcher/releases/releases`;
}

function isGamePayloadKey(key) {
  const normalized = key.toLowerCase();
  return normalized.startsWith(`${PREFIX}/`) &&
    normalized !== `${PREFIX}/manifest.json` &&
    !normalized.startsWith(`${PREFIX}/launcher/`);
}

async function fetchFromB2(method, key, range, version, cacheTtl) {
  const encodedKey = encodeS3Key(key);
  const canonicalUri = `/${BUCKET}/${encodedKey}`;
  // The version param is signed and sent to B2, which ignores unknown query params; its only
  // job is to make the subrequest URL (and thus the edge-cache key) content-addressed.
  const canonicalQuery = version ? `v=${uriEncode(version)}` : "";
  const originUrl = `${ORIGIN_BASE}${canonicalUri}${canonicalQuery ? `?${canonicalQuery}` : ""}`;
  const amzDate = toAmzDate(new Date());
  const dateStamp = amzDate.slice(0, 8);
  const payloadHash = "UNSIGNED-PAYLOAD";
  // Range is deliberately NOT part of the signed headers: SigV4 only requires host and
  // x-amz-* headers, and Cloudflare's edge cache rewrites/strips Range when it coalesces
  // concurrent requests or slices a cached object. Signing it is what used to force ranged
  // requests to bypass the cache (B2 answered 400 on the rewritten header).
  const headersToSign = {
    host: ORIGIN_HOST,
    "x-amz-content-sha256": payloadHash,
    "x-amz-date": amzDate,
  };

  const signedHeaderNames = Object.keys(headersToSign).sort();
  const canonicalHeaders = signedHeaderNames.map(name => `${name}:${headersToSign[name]}\n`).join("");
  const signedHeaders = signedHeaderNames.join(";");
  const canonicalRequest = [method, canonicalUri, canonicalQuery, canonicalHeaders, signedHeaders, payloadHash].join("\n");
  const credentialScope = `${dateStamp}/${REGION}/${SERVICE}/aws4_request`;
  const stringToSign = ["AWS4-HMAC-SHA256", amzDate, credentialScope, await sha256Hex(canonicalRequest)].join("\n");
  const signingKey = await getSignatureKey(B2_SECRET_ACCESS_KEY, dateStamp, REGION, SERVICE);
  const signature = await hmacHex(signingKey, stringToSign);
  const authorization = `AWS4-HMAC-SHA256 Credential=${B2_ACCESS_KEY_ID}/${credentialScope}, SignedHeaders=${signedHeaders}, Signature=${signature}`;

  const fetchHeaders = new Headers();
  for (const name of signedHeaderNames) fetchHeaders.set(name, headersToSign[name]);
  fetchHeaders.set("Authorization", authorization);
  if (range) fetchHeaders.set("Range", range);

  return fetch(originUrl, {
    method,
    headers: fetchHeaders,
    cf: { cacheEverything: true, cacheTtl },
  });
}

function cacheableResponse(originResponse, noClientCache = false, key = "") {
  const headers = new Headers(originResponse.headers);
  if (noClientCache) {
    headers.set("Cache-Control", "no-store, no-cache, must-revalidate");
    headers.set("Pragma", "no-cache");
    headers.set("Expires", "0");
  } else {
    headers.set("Cache-Control", `public, max-age=${CACHE_SECONDS}, immutable`);
    headers.set("CDN-Cache-Control", `public, max-age=${CACHE_SECONDS}`);
    headers.set("Cloudflare-CDN-Cache-Control", `public, max-age=${CACHE_SECONDS}`);
  }
  headers.set("Access-Control-Allow-Origin", "*");
  headers.set("Access-Control-Allow-Methods", "GET, HEAD, OPTIONS");
  headers.set("Accept-Ranges", "bytes");
  headers.delete("Set-Cookie");
  applyGamePayloadHeaders(headers, key);
  return new Response(originResponse.body, { status: originResponse.status, statusText: originResponse.statusText, headers });
}

function withHeaders(response, extra, method, key = "") {
  const headers = new Headers(response.headers);
  for (const [key, value] of Object.entries(corsHeaders(extra))) headers.set(key, value);
  applyGamePayloadHeaders(headers, key);
  if (method === "HEAD") return new Response(null, { status: response.status, statusText: response.statusText, headers });
  return new Response(response.body, { status: response.status, statusText: response.statusText, headers });
}

function applyGamePayloadHeaders(headers, key) {
  if (!isGamePayloadKey(key)) return;

  headers.set("Content-Type", "application/octet-stream");
  headers.set("Content-Disposition", "attachment");
  headers.set("X-Content-Type-Options", "nosniff");
  appendHeaderDirective(headers, "Cache-Control", "no-transform");
  appendHeaderDirective(headers, "CDN-Cache-Control", "no-transform");
  appendHeaderDirective(headers, "Cloudflare-CDN-Cache-Control", "no-transform");
}

function appendHeaderDirective(headers, name, directive) {
  const current = headers.get(name);
  if (!current) {
    headers.set(name, directive);
    return;
  }

  if (!current.split(",").some(value => value.trim().toLowerCase() === directive)) {
    headers.set(name, `${current}, ${directive}`);
  }
}

function corsHeaders(extra = {}) {
  return {
    "Access-Control-Allow-Origin": "*",
    "Access-Control-Allow-Methods": "GET, HEAD, OPTIONS",
    "Access-Control-Allow-Headers": "Range, Content-Type, Authorization, X-Amz-Date, X-Amz-Content-Sha256",
    ...extra,
  };
}

function encodeS3Key(key) {
  return key.split("/").map(segment => uriEncode(segment)).join("/");
}

function uriEncode(value) {
  return encodeURIComponent(value).replace(/[!'()*]/g, c => `%${c.charCodeAt(0).toString(16).toUpperCase()}`);
}

function toAmzDate(date) {
  return date.toISOString().replace(/[:-]|\.\d{3}/g, "");
}

async function sha256Hex(message) {
  const data = new TextEncoder().encode(message);
  const digest = await crypto.subtle.digest("SHA-256", data);
  return hex(digest);
}

async function hmac(key, message) {
  const cryptoKey = await crypto.subtle.importKey("raw", key, { name: "HMAC", hash: "SHA-256" }, false, ["sign"]);
  return crypto.subtle.sign("HMAC", cryptoKey, new TextEncoder().encode(message));
}

async function hmacHex(key, message) {
  return hex(await hmac(key, message));
}

async function getSignatureKey(secret, dateStamp, regionName, serviceName) {
  const encoder = new TextEncoder();
  const kDate = await hmac(encoder.encode(`AWS4${secret}`), dateStamp);
  const kRegion = await hmac(kDate, regionName);
  const kService = await hmac(kRegion, serviceName);
  return hmac(kService, "aws4_request");
}

function hex(buffer) {
  return [...new Uint8Array(buffer)].map(b => b.toString(16).padStart(2, "0")).join("");
}
