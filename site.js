'use strict';
(() => {
  if (window.self !== window.top && location.hostname !== '127.0.0.1' && location.hostname !== 'localhost') {
    let crossOrigin = true;
    try { crossOrigin = window.top.location.origin !== window.location.origin; } catch { crossOrigin = true; }
    if (crossOrigin) {
      document.documentElement.style.display = 'none';
      try { window.top.location.replace(window.location.href); } catch {}
      return;
    }
  }
  const $ = (id) => document.getElementById(id);

  // Theme toggle
  let dark = (localStorage.getItem("aurawall.site.theme") || "dark") !== "light";
  const applyTheme = (d) => {
    dark = d;
    document.documentElement.dataset.theme = d ? "dark" : "light";
    localStorage.setItem("aurawall.site.theme", d ? "dark" : "light");
    const img = $("heroShotImg");
    if (img) img.src = d ? "assets/aurawall-dark.jpg?v=4" : "assets/aurawall-light.jpg?v=4";
    const z = $("zoomModalImg");
    if (z) z.src = d ? "assets/aurawall-dark.jpg?v=4" : "assets/aurawall-light.jpg?v=4";
  };
  applyTheme(dark);
  $("btnTheme")?.addEventListener("click", () => applyTheme(!dark));
  $("btnShotMode")?.addEventListener("click", () => applyTheme(!dark));

  // Spring sliding nav pills
  const nav = $("siteNav");
  const selPill = $("selPill");
  const ghostPill = $("ghostPill");
  const movePill = (pill, el, instant = false) => {
    if (!pill || !el || !nav) return;
    const nr = nav.getBoundingClientRect();
    const er = el.getBoundingClientRect();
    if (instant) pill.style.transition = "none";
    pill.style.width = `${er.width}px`;
    pill.style.transform = `translate3d(${er.left - nr.left}px,0,0)`;
    if (instant) { void pill.offsetWidth; pill.style.transition = ""; }
  };

  if (nav) {
    const links = [...nav.querySelectorAll("a")];
    const setActive = (link, instant = false) => {
      links.forEach((a) => a.removeAttribute("aria-current"));
      link.setAttribute("aria-current", "location");
      movePill(selPill, link, instant);
    };
    setActive(links[0], true);
    links.forEach((a) => {
      a.addEventListener("click", () => setActive(a));
      a.addEventListener("pointerenter", () => {
        if (a.getAttribute("aria-current") === "location") { ghostPill.classList.remove("visible"); return; }
        movePill(ghostPill, a);
        ghostPill.classList.add("visible");
      });
    });
    nav.addEventListener("pointerleave", () => ghostPill.classList.remove("visible"));
    window.addEventListener("resize", () => {
      const cur = nav.querySelector('a[aria-current="location"]') || links[0];
      movePill(selPill, cur, true);
    });
  }

  // Toast
  const showToast = (msg) => {
    const t = $("toast");
    if (!t) return;
    t.textContent = msg;
    t.classList.add("show");
    clearTimeout(t._tm);
    t._tm = setTimeout(() => t.classList.remove("show"), 2600);
  };

  // Copy SHA-256
  $("btnCopySha")?.addEventListener("click", async () => {
    const code = $("shaCode")?.textContent?.trim() || "";
    try {
      await navigator.clipboard.writeText(code);
      showToast(document.documentElement.lang === "vi" ? "Đã sao chép SHA-256!" : "Copied SHA-256 checksum!");
    } catch {
      showToast(code);
    }
  });

  // Zoom modal
  const dlg = $("zoomModal");
  $("shotFrame")?.addEventListener("click", () => dlg?.showModal());
  $("btnCloseModal")?.addEventListener("click", () => dlg?.close());
  dlg?.addEventListener("click", (e) => { if (e.target === dlg) dlg.close(); });
})();
