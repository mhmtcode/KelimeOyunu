// KEL-50: yönetim girişi. Yazma isteklerinde X-Admin-Request başlığı zorunlu (CSRF koruması).
"use strict";
async function adminApi(path, opts = {}) {
  const res = await fetch("/api/admin" + path, {
    method: opts.method || "GET",
    credentials: "same-origin",
    headers: { "Content-Type": "application/json", "X-Admin-Request": "1" },
    body: opts.body ? JSON.stringify(opts.body) : undefined,
  });
  let data = null;
  try { data = await res.json(); } catch { /* boş cevap */ }
  if (res.status === 401 && !opts.allow401 && !location.pathname.startsWith("/admin/login")) { location.href = "/admin/login"; }
  if (!res.ok) throw new Error((data && data.error) || "İstek başarısız (" + res.status + ")");
  return data;
}

const form = document.getElementById("login-form");
if (form) {
  const err = document.getElementById("error");
  form.addEventListener("submit", async (e) => {
    e.preventDefault();
    const btn = form.querySelector("button");
    btn.disabled = true; err.hidden = true;
    try {
      await adminApi("/login", { method: "POST", allow401: true,
        body: { user: document.getElementById("user").value, password: document.getElementById("password").value } });
      location.href = "/admin";
    } catch (ex) {
      err.textContent = ex.message; err.hidden = false;
      document.getElementById("password").value = "";
    } finally { btn.disabled = false; }
  });
}

const logout = document.getElementById("logout");
if (logout) {
  adminApi("/me").then((me) => { document.getElementById("who").textContent = me.user; }).catch(() => {});
  logout.addEventListener("click", async () => {
    try { await adminApi("/logout", { method: "POST" }); } finally { location.href = "/admin/login"; }
  });
}
