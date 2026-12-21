// Video Downloader - License backend (Cloudflare Worker + KV)
//
// Bindings / secrets needed:
//   KV namespace binding:  LICENSES
//   Secret:                ADMIN_PASSWORD
//   Secret:                TOKEN_SECRET   (any long random text)
//
// GitHub Pages can only host the static admin panel page; it cannot run
// this backend or store codes securely. That is why the API lives here.

const PLANS = {
  "1day": 24 * 60 * 60 * 1000,
  "6months": 182 * 24 * 60 * 60 * 1000,
  "1year": 365 * 24 * 60 * 60 * 1000,
};

function corsHeaders() {
  return {
    "Access-Control-Allow-Origin": "*",
    "Access-Control-Allow-Methods": "GET, POST, OPTIONS",
    "Access-Control-Allow-Headers": "Content-Type, Authorization",
  };
}

function json(data, status = 200) {
  return new Response(JSON.stringify(data), {
    status,
    headers: { "Content-Type": "application/json", ...corsHeaders() },
  });
}

async function sha256Hex(text) {
  const buf = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(text));
  return [...new Uint8Array(buf)].map((b) => b.toString(16).padStart(2, "0")).join("");
}

async function hmacHex(secret, text) {
  const key = await crypto.subtle.importKey(
    "raw", new TextEncoder().encode(secret),
    { name: "HMAC", hash: "SHA-256" }, false, ["sign"]
  );
  const sig = await crypto.subtle.sign("HMAC", key, new TextEncoder().encode(text));
  return [...new Uint8Array(sig)].map((b) => b.toString(16).padStart(2, "0")).join("");
}

function generateCode() {
  const alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
  const groups = [];
  for (let g = 0; g < 4; g++) {
    const buf = new Uint8Array(4);
    crypto.getRandomValues(buf);
    groups.push([...buf].map((b) => alphabet[b % alphabet.length]).join(""));
  }
  return "VD-" + groups.join("-");
}

function randomId() {
  const buf = new Uint8Array(8);
  crypto.getRandomValues(buf);
  return [...buf].map((b) => b.toString(16).padStart(2, "0")).join("");
}

async function getIndex(env) {
  const raw = await env.LICENSES.get("index");
  return raw ? JSON.parse(raw) : [];
}

async function saveLicense(env, lic) {
  await env.LICENSES.put("lic:" + lic.code_hash, JSON.stringify(lic));
}

async function activateOrValidate(request, env) {
  const body = await request.json().catch(() => ({}));
  const code = String(body.code || "").trim().toUpperCase();
  const deviceId = String(body.device_id || "");
  const deviceName = String(body.device_name || "");
  if (!code || !deviceId) return json({ ok: false, error: "invalid request" }, 400);

  const hash = await sha256Hex(code);
  const raw = await env.LICENSES.get("lic:" + hash);
  if (!raw) return json({ ok: false, error: "invalid activation code" }, 404);
  const lic = JSON.parse(raw);

  if (lic.status === "revoked")
    return json({ ok: false, error: "this code has been revoked by admin" }, 403);

  const now = Date.now();
  if (!lic.device_id) {
    lic.device_id = deviceId;
    lic.device_name = deviceName;
    lic.status = "active";
    lic.activated_at = new Date(now).toISOString();
    lic.expires_at = new Date(now + PLANS[lic.plan]).toISOString();
  } else if (lic.device_id !== deviceId) {
    return json({ ok: false, error: "this code is already activated on another device" }, 403);
  }

  if (lic.expires_at && now > Date.parse(lic.expires_at)) {
    return json({
      ok: false,
      error: "subscription expired on " + new Date(lic.expires_at).toDateString(),
    }, 403);
  }

  lic.last_seen_at = new Date(now).toISOString();
  if (deviceName) lic.device_name = deviceName;
  await saveLicense(env, lic);

  const token = await hmacHex(env.TOKEN_SECRET || "change-me",
    `${lic.id}|${lic.device_id}|${lic.expires_at}`);
  return json({ ok: true, plan: lic.plan, expires_at: lic.expires_at, token });
}

async function requireAdmin(request, env) {
  const auth = request.headers.get("Authorization") || "";
  if (!auth.startsWith("Bearer ")) return false;
  const given = auth.slice(7);
  const storedHash = await env.LICENSES.get("admin_password_hash");
  if (storedHash) return (await sha256Hex(given)) === storedHash;
  return given === (env.ADMIN_PASSWORD || "");
}

async function adminChangePassword(request, env) {
  const body = await request.json().catch(() => ({}));
  const next = String(body.new_password || "");
  if (next.length < 6)
    return json({ ok: false, error: "password kam az kam 6 characters ka ho" }, 400);
  await env.LICENSES.put("admin_password_hash", await sha256Hex(next));
  return json({ ok: true });
}

function publicLicense(lic) {
  let status = lic.status;
  if (status === "active" && lic.expires_at && Date.now() > Date.parse(lic.expires_at))
    status = "expired";
  return {
    id: lic.id,
    code_prefix: lic.code_prefix,
    code: lic.code || null,
    plan: lic.plan,
    note: lic.note,
    status,
    device_id: (lic.device_id || "").slice(0, 10),
    device_name: lic.device_name || "",
    created_at: lic.created_at,
    activated_at: lic.activated_at || null,
    expires_at: lic.expires_at || null,
    last_seen_at: lic.last_seen_at || null,
  };
}

async function adminList(env) {
  const index = await getIndex(env);
  const licenses = [];
  for (const hash of index) {
    const raw = await env.LICENSES.get("lic:" + hash);
    if (raw) licenses.push(publicLicense(JSON.parse(raw)));
  }
  licenses.sort((a, b) => Date.parse(b.created_at) - Date.parse(a.created_at));
  return json({ ok: true, licenses });
}

async function adminCreate(request, env) {
  const body = await request.json().catch(() => ({}));
  if (!PLANS[body.plan])
    return json({ ok: false, error: "plan must be 1day, 6months or 1year" }, 400);
  const code = generateCode();
  const lic = {
    id: randomId(),
    code_hash: await sha256Hex(code),
    code_prefix: code.slice(0, 9) + "…",
    code,
    plan: body.plan,
    note: String(body.note || "").trim(),
    status: "unused",
    device_id: "",
    device_name: "",
    created_at: new Date().toISOString(),
    activated_at: null,
    expires_at: null,
    last_seen_at: null,
  };
  await saveLicense(env, lic);
  const index = await getIndex(env);
  index.push(lic.code_hash);
  await env.LICENSES.put("index", JSON.stringify(index));
  // Full code is shown only once. Only its hash is stored.
  return json({ ok: true, code, license: publicLicense(lic) });
}

async function adminAction(request, env) {
  const body = await request.json().catch(() => ({}));
  const index = await getIndex(env);
  let found = null;
  for (const hash of index) {
    const raw = await env.LICENSES.get("lic:" + hash);
    if (!raw) continue;
    const lic = JSON.parse(raw);
    if (lic.id === body.id) { found = lic; break; }
  }
  if (!found) return json({ ok: false, error: "license not found" }, 404);
  const lic = found;
  const now = Date.now();

  switch (body.action) {
    case "revoke":
      lic.status = "revoked";
      break;
    case "unrevoke":
      lic.status = lic.device_id ? "active" : "unused";
      break;
    case "reset_device":
      lic.device_id = "";
      lic.device_name = "";
      if (lic.status !== "revoked") lic.status = "unused";
      break;
    case "extend": {
      if (!PLANS[body.plan]) return json({ ok: false, error: "invalid plan" }, 400);
      const base = lic.expires_at && Date.parse(lic.expires_at) > now
        ? Date.parse(lic.expires_at) : now;
      lic.expires_at = new Date(base + PLANS[body.plan]).toISOString();
      if (lic.status === "revoked") lic.status = "active";
      break;
    }
    case "delete": {
      await env.LICENSES.delete("lic:" + lic.code_hash);
      const next = index.filter((h) => h !== lic.code_hash);
      await env.LICENSES.put("index", JSON.stringify(next));
      return json({ ok: true });
    }
    default:
      return json({ ok: false, error: "unknown action" }, 400);
  }
  await saveLicense(env, lic);
  return json({ ok: true });
}

export default {
  async fetch(request, env) {
    if (request.method === "OPTIONS")
      return new Response(null, { headers: corsHeaders() });

    const url = new URL(request.url);
    try {
      if (url.pathname === "/api/activate" || url.pathname === "/api/validate")
        return await activateOrValidate(request, env);

      if (url.pathname.startsWith("/api/admin/")) {
        if (!(await requireAdmin(request, env)))
          return json({ ok: false, error: "wrong admin password" }, 401);
        if (url.pathname === "/api/admin/licenses") return await adminList(env);
        if (url.pathname === "/api/admin/create") return await adminCreate(request, env);
        if (url.pathname === "/api/admin/action") return await adminAction(request, env);
        if (url.pathname === "/api/admin/change-password") return await adminChangePassword(request, env);
      }

      if (url.pathname === "/")
        return json({ ok: true, service: "Video Downloader license API" });

      return json({ ok: false, error: "not found" }, 404);
    } catch (err) {
      return json({ ok: false, error: String(err && err.message || err) }, 500);
    }
  },
};
