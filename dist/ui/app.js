(() => {
  const pending = new Map();
  let seq = 1;
  let state = { config: null, telemetry: null };
  let activeTab = "library";
  let activeFilter = "all";
  let searchTerm = "";
  let saveTimer = null;
  let paletteIdx = 0;
  let paletteMatches = [];

  const $ = (id) => document.getElementById(id);
  const MEDIA_BASE = new URLSearchParams(window.location.search).get("mediaBase") || "";
  let activePreviewCleanup = null;

  function mediaPreviewUrl(itemId) {
    if (!MEDIA_BASE || !itemId) return "";
    return `${MEDIA_BASE}/media?id=${encodeURIComponent(itemId)}`;
  }

  // Smooth zero-bloat hover-to-play preview for Video & GIF cards (and #01 Featured Video!)
  function attachHoverVideoPreview(containerEl, mountEl, item) {
    if (!containerEl || !mountEl || !item) return;
    const isVideo = item.Type === "Video";
    const isGif = item.Type === "Gif";
    if (!isVideo && !isGif) return;
    const url = mediaPreviewUrl(item.Id);
    if (!url) return;

    let delayTimer = null;
    let videoEl = null;
    let gifImgEl = null;
    let pillEl = null;
    let barEl = null;

    const stopPreview = () => {
      clearTimeout(delayTimer);
      delayTimer = null;
      containerEl.classList.remove("is-previewing");
      if (videoEl) {
        try { videoEl.pause(); videoEl.removeAttribute("src"); videoEl.load(); } catch {}
        videoEl.remove();
        videoEl = null;
      }
      if (gifImgEl) {
        gifImgEl.removeAttribute("src");
        gifImgEl.remove();
        gifImgEl = null;
      }
      if (pillEl) { pillEl.remove(); pillEl = null; }
      if (barEl) { barEl.remove(); barEl = null; }
      if (activePreviewCleanup === stopPreview) activePreviewCleanup = null;
    };

    const startPreview = () => {
      if (activePreviewCleanup && activePreviewCleanup !== stopPreview) activePreviewCleanup();
      activePreviewCleanup = stopPreview;

      pillEl = document.createElement("span");
      pillEl.className = "wp-preview-pill";
      pillEl.innerHTML = `<span class="dot-live"></span><span>PREVIEW</span>`;
      mountEl.appendChild(pillEl);

      if (isVideo) {
        barEl = document.createElement("span");
        barEl.className = "wp-preview-bar";
        barEl.innerHTML = `<i></i>`;
        mountEl.appendChild(barEl);

        videoEl = document.createElement("video");
        videoEl.className = "wp-hover-video";
        videoEl.muted = true;
        videoEl.loop = true;
        videoEl.playsInline = true;
        videoEl.preload = "metadata";
        videoEl.src = url;

        videoEl.addEventListener("playing", () => {
          if (videoEl) videoEl.classList.add("is-playing");
          containerEl.classList.add("is-previewing");
        });
        videoEl.addEventListener("timeupdate", () => {
          if (videoEl && barEl && videoEl.duration > 0) {
            const pct = Math.min(100, (videoEl.currentTime / videoEl.duration) * 100);
            barEl.firstChild.style.width = `${pct.toFixed(1)}%`;
          }
        });
        videoEl.addEventListener("error", stopPreview);

        mountEl.appendChild(videoEl);
        const p = videoEl.play();
        if (p && typeof p.catch === "function") p.catch(() => {});
      } else if (isGif) {
        gifImgEl = document.createElement("img");
        gifImgEl.className = "wp-hover-video";
        gifImgEl.src = url;
        gifImgEl.onload = () => {
          if (gifImgEl) gifImgEl.classList.add("is-playing");
          containerEl.classList.add("is-previewing");
        };
        mountEl.appendChild(gifImgEl);
      }
    };

    containerEl.addEventListener("pointerenter", () => {
      clearTimeout(delayTimer);
      delayTimer = setTimeout(startPreview, 110);
    });
    containerEl.addEventListener("pointerleave", stopPreview);
  }

  // Persist Studio-only UI preferences (theme & floating motion)
  const readPref = (k, def) => { try { const v = localStorage.getItem(k); return v === null ? def : v; } catch { return def; } };
  const writePref = (k, v) => { try { localStorage.setItem(k, v); } catch {} };

  let isDark = readPref("aurawall.theme", "dark") !== "light";
  let floatPaused = readPref("aurawall.floatPaused", "false") === "true";

  const I18N = {
    vi: {
      workspace: "Workspace",
      search_ph: "Tìm hình nền, bật CAS <2K, Game Mode…",
      btn_freeze: "Ảnh tĩnh",
      btn_import: "Thêm Media",
      btn_workshop: "Quét Steam Workshop",
      btn_workshop_short: "Steam Workshop",
      btn_next_full: "Đổi hình nền tiếp",
      btn_trim: "Dọn RAM Engine ngay",
      act_reattach: "Gắn lại lớp Desktop",
      act_cache: "Mở thư mục Cache",
      act_quit: "Tắt hoàn toàn Engine",
      nav_library: "Khám phá",
      nav_sharpen: "Làm nét <2K",
      nav_gamemode: "Game Mode",
      nav_effects: "Hiệu ứng & Audio",
      nav_system: "Màn hình & Lịch",
      hero_eyebrow: "AURAWALL / DIRECT3D 11 ENGINE",
      hero_title: "Hình nền sống",
      hero_emphasis: "siêu mượt & nhẹ RAM?",
      hero_desc: "Vào game tự hóa ảnh tĩnh 0% GPU, thoát game chạy tiếp đúng giây. Video & ảnh dưới 2K tự làm sắc nét bằng AMD CAS trên GPU.",
      fact_ram_title: "RAM Engine",
      fact_gpu_title: "Trạng thái GPU",
      fact_cas_title: "Auto-Sharpen <2K",
      fact_lib_title: "Thư viện & Pin",
      active_wall_label: "HÌNH NỀN ĐANG CHẠY",
      btn_tune_cas: "Chỉnh làm nét CAS",
      quick_ctrl_label: "ĐIỀU KHIỂN NHANH",
      lbl_fillmode: "Chế độ hiển thị",
      lbl_speed: "Tốc độ phát",
      lbl_volume: "Âm lượng Video",
      lbl_mute: "Tắt tiếng",
      lbl_parallax: "Nghiêng theo chuột (Parallax)",
      lbl_breathing: "Zoom thở nhẹ (Living Photo)",
      lib_eyebrow: "THƯ VIỆN HÌNH NỀN",
      filter_all: "Tất cả",
      filter_fav: "Yêu thích",
      filter_image: "Ảnh",
      filter_below2k: "< 2K (CAS)",
      sharpen_h1_a: "Tự làm sắc nét",
      sharpen_h1_b: "dưới 2K",
      gm_h1_a: "Vào game hóa",
      gm_h1_b: "ảnh tĩnh 0% GPU"
    },
    en: {
      workspace: "Workspace",
      search_ph: "Search wallpapers, CAS <2K, Game Mode…",
      btn_freeze: "Freeze",
      btn_import: "Import Media",
      btn_workshop: "Scan Steam Workshop",
      btn_workshop_short: "Steam Workshop",
      btn_next_full: "Next Wallpaper",
      btn_trim: "Trim Engine RAM",
      act_reattach: "Re-attach Desktop Layer",
      act_cache: "Open Cache Folder",
      act_quit: "Quit Engine Completely",
      nav_library: "Explore",
      nav_sharpen: "Sharpen <2K",
      nav_gamemode: "Game Mode",
      nav_effects: "FX & Audio",
      nav_system: "Displays & Schedule",
      hero_eyebrow: "AURAWALL / DIRECT3D 11 ENGINE",
      hero_title: "Live desktop",
      hero_emphasis: "ultra-light & sharp?",
      hero_desc: "Freezes video to static 0% GPU image when gaming and resumes at the exact second. Auto-sharpens <2K media in real-time with AMD CAS.",
      fact_ram_title: "Engine RAM",
      fact_gpu_title: "GPU State",
      fact_cas_title: "Auto-Sharpen <2K",
      fact_lib_title: "Library & Power",
      active_wall_label: "ACTIVE WALLPAPER",
      btn_tune_cas: "Tune CAS Sharpen",
      quick_ctrl_label: "QUICK CONTROLS",
      lbl_fillmode: "Fill Mode",
      lbl_speed: "Playback Speed",
      lbl_volume: "Video Volume",
      lbl_mute: "Mute",
      lbl_parallax: "Mouse 3D Parallax",
      lbl_breathing: "Breathing Zoom (Living Photo)",
      lib_eyebrow: "WALLPAPER LIBRARY",
      filter_all: "All",
      filter_fav: "Favorites",
      filter_image: "Images",
      filter_below2k: "< 2K (CAS)",
      sharpen_h1_a: "Auto-sharpen",
      sharpen_h1_b: "below 2K",
      gm_h1_a: "Gaming freeze",
      gm_h1_b: "0% GPU static"
    }
  };

  function bridgeCall(action, payloadObj) {
    return new Promise((resolve) => {
      if (!window.chrome || !window.chrome.webview) {
        resolve({ ok: false, error: "WebView2 bridge unavailable" });
        return;
      }
      const reqId = "r" + (seq++);
      pending.set(reqId, resolve);
      const payload = typeof payloadObj === "string" ? payloadObj : (payloadObj ? JSON.stringify(payloadObj) : "");
      window.chrome.webview.postMessage({ reqId, action, payload });
      setTimeout(() => {
        if (pending.has(reqId)) {
          pending.delete(reqId);
          resolve({ ok: false, error: "IPC timeout" });
        }
      }, 30000);
    });
  }

  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.addEventListener("message", (ev) => {
      const msg = ev.data;
      if (!msg) return;
      if (msg.reqId === "__push_library_refresh") {
        loadFullState();
        showToast("Đã nhập hình nền mới bằng kéo-thả!");
        return;
      }
      const fn = pending.get(msg.reqId);
      if (fn) {
        pending.delete(msg.reqId);
        fn(msg);
      }
    });
  }

  function showToast(text) {
    const t = $("toast");
    $("toastText").textContent = text;
    t.classList.add("show");
    clearTimeout(t._tm);
    t._tm = setTimeout(() => t.classList.remove("show"), 2800);
  }

  function applyTheme(dark, notifyHost = true) {
    isDark = dark;
    document.documentElement.dataset.theme = dark ? "dark" : "light";
    writePref("aurawall.theme", dark ? "dark" : "light");
    const lang = state.config?.Language || "vi";
    $("popThemeLabel").textContent = lang === "en"
      ? (dark ? "Switch to light theme" : "Switch to dark theme")
      : (dark ? "Chuyển sang giao diện Sáng" : "Chuyển sang giao diện Tối Navy");
    if (notifyHost) bridgeCall("set_window_theme", dark ? "dark" : "light");
  }

  function applyFloatPaused(paused) {
    floatPaused = paused;
    document.documentElement.dataset.floatPaused = String(paused);
    writePref("aurawall.floatPaused", String(paused));
    const lang = state.config?.Language || "vi";
    $("popFloatLabel").textContent = lang === "en"
      ? (paused ? "Resume floating motion" : "Pause floating motion")
      : (paused ? "Bật lại hiệu ứng nổi" : "Tạm dừng hiệu ứng nổi");
  }

  // Exact giahuydevtrai.online spring-sliding selected-pill & ghost-pill indicator!
  function positionNavPill(pillEl, targetBtn, immediate = false) {
    if (!pillEl || !targetBtn) return;
    const navRect = $("mainNav").getBoundingClientRect();
    const btnRect = targetBtn.getBoundingClientRect();
    const left = btnRect.left - navRect.left;
    if (immediate) pillEl.style.transition = "none";
    pillEl.style.width = `${btnRect.width}px`;
    pillEl.style.transform = `translate3d(${left}px, 0, 0)`;
    if (immediate) {
      void pillEl.offsetWidth;
      pillEl.style.transition = "";
    }
  }

  function positionFilterPill(immediate = false) {
    const activeChip = $("filterChips")?.querySelector(".filter-chip.active");
    const pill = $("filterActivePill");
    if (!activeChip || !pill) return;
    const barRect = $("filterChips").getBoundingClientRect();
    const chipRect = activeChip.getBoundingClientRect();
    const left = chipRect.left - barRect.left;
    if (immediate) pill.style.transition = "none";
    pill.style.width = `${chipRect.width}px`;
    pill.style.transform = `translate3d(${left}px, 0, 0)`;
    if (immediate) {
      void pill.offsetWidth;
      pill.style.transition = "";
    }
  }

  function switchTab(nextTab) {
    if (nextTab === activeTab) return;
    const prevEl = $("tab-" + activeTab);
    const nextEl = $("tab-" + nextTab);
    if (!nextEl) return;

    activeTab = nextTab;
    document.querySelectorAll(".nav-tab").forEach((b) => {
      const isCur = b.getAttribute("data-tab") === nextTab;
      if (isCur) {
        b.setAttribute("aria-current", "page");
        positionNavPill($("navSelectedPill"), b);
      } else {
        b.removeAttribute("aria-current");
      }
    });

    if (prevEl) {
      prevEl.classList.remove("active", "is-entering");
      prevEl.classList.add("is-exiting");
      setTimeout(() => {
        prevEl.classList.remove("is-exiting");
        nextEl.classList.add("active", "is-entering");
        window.scrollTo({ top: 0, behavior: "smooth" });
        if (nextTab === "library") requestAnimationFrame(() => positionFilterPill(true));
        setTimeout(() => nextEl.classList.remove("is-entering"), 520);
      }, 135);
    } else {
      nextEl.classList.add("active", "is-entering");
    }
  }

  // Subtle magnetic mouse parallax on the floating spatial stickers in Hero!
  function wireStickerParallax() {
    const stage = $("heroStage");
    if (!stage) return;
    stage.addEventListener("pointermove", (e) => {
      if (floatPaused) return;
      const r = stage.getBoundingClientRect();
      const nx = ((e.clientX - r.left) / r.width - 0.5) * 2;
      const ny = ((e.clientY - r.top) / r.height - 0.5) * 2;
      stage.querySelectorAll(".sticker").forEach((el, idx) => {
        const depth = (idx % 3 + 1) * 3.5;
        el.style.marginLeft = `${(nx * depth).toFixed(1)}px`;
        el.style.marginTop = `${(ny * depth).toFixed(1)}px`;
      });
    });
    stage.addEventListener("pointerleave", () => {
      stage.querySelectorAll(".sticker").forEach((el) => {
        el.style.marginLeft = "0px";
        el.style.marginTop = "0px";
      });
    });
  }

  function toCacheUrl(localPath) {
    if (!localPath) return "";
    const norm = localPath.replace(/\\/g, "/");
    const idx = norm.toLowerCase().indexOf("/aurawall/cache/");
    if (idx >= 0) {
      return "https://cache.aurawall.local/" + encodeURI(norm.substring(idx + "/aurawall/cache/".length)) + "?v=2";
    }
    return "";
  }

  function isItemBelow2K(it) {
    if (!it || it.Type === "Shader") return false;
    if (!it.NativeWidth || !it.NativeHeight) return false;
    const tw = (state.config?.Sharpen?.ThresholdWidth) || 2560;
    const th = (state.config?.Sharpen?.ThresholdHeight) || 1440;
    return (it.NativeWidth * it.NativeHeight) < (tw * th);
  }

  async function loadFullState() {
    const res = await bridgeCall("get_state");
    if (!res.ok || !res.data) return;
    const parsed = JSON.parse(res.data);
    state.config = parsed.config;
    state.telemetry = parsed.telemetry;
    applyI18n(state.config.Language || "vi");
    syncControlsFromConfig();
    renderLibrary();
    renderInspector();
    renderBelow2KList();
    renderRules();
    renderMonitors();
    renderScheduleDropdowns();
    renderTelemetry();
    requestAnimationFrame(() => {
      const curTab = document.querySelector(`.nav-tab[data-tab="${activeTab}"]`);
      positionNavPill($("navSelectedPill"), curTab, true);
      positionFilterPill(true);
    });
  }

  async function pollTelemetry() {
    const res = await bridgeCall("get_telemetry");
    if (res.ok && res.data) {
      state.telemetry = JSON.parse(res.data);
      renderTelemetry();
    }
  }

  function scheduleSaveConfig() {
    clearTimeout(saveTimer);
    saveTimer = setTimeout(async () => {
      if (!state.config) return;
      const res = await bridgeCall("apply_config", state.config);
      if (res.ok && res.data) {
        state.telemetry = JSON.parse(res.data);
        renderTelemetry();
      }
    }, 100);
  }

  function applyI18n(lang) {
    const dict = I18N[lang] || I18N.vi;
    $("popLangLabel").textContent = lang === "en" ? "Language: English" : "Ngôn ngữ: Tiếng Việt";
    applyTheme(isDark, false);
    applyFloatPaused(floatPaused);
    document.querySelectorAll("[data-i18n]").forEach((el) => {
      const k = el.getAttribute("data-i18n");
      if (dict[k]) el.textContent = dict[k];
    });
    requestAnimationFrame(() => {
      const curTab = document.querySelector(`.nav-tab[data-tab="${activeTab}"]`);
      positionNavPill($("navSelectedPill"), curTab, true);
      positionFilterPill(true);
    });
  }

  function renderTelemetry() {
    const t = state.telemetry;
    if (!t) return;

    const label = t.EngineState || "Live";
    const isFrozen = label.startsWith("Frozen");
    const isPaused = label === "Paused";

    const dot = $("statusDot");
    dot.className = "status-dot" + (isFrozen ? " frozen" : (isPaused ? " paused" : ""));
    $("btnQuickFreeze").classList.toggle("is-active", isFrozen);
    $("btnQuickPause").classList.toggle("is-active", isPaused);

    const ramText = `${t.WorkingSetMb.toFixed(1)} MB`;
    const gpuText = t.ZeroVramActive ? "0% GPU" : `${Math.round(t.CurrentFps || 0)} FPS`;

    $("statusPillText").textContent = `${label.toUpperCase()} · ${gpuText} · ${ramText}`;
    $("stkRamLabel").textContent = `${ramText} RAM`;
    $("stkFreeze").classList.toggle("is-lit", isFrozen);
    $("stkCas").classList.toggle("is-lit", !!t.AutoSharpenActive);
    $("stkCasLabel").textContent = t.AutoSharpenActive
      ? `CAS ON ${Math.round((t.EffectiveSharpenStrength || 0) * 100)}%`
      : "CAS <2K Auto";

    // 4 KPI Bento Facts
    $("factRamVal").textContent = ramText;
    $("factRamNote").textContent = t.ZeroVramActive
      ? "Zero-VRAM Freeze đang bật · 0 MB VRAM"
      : "Click để dọn RAM · Đóng Studio = 0 MB UI";

    $("factGpuVal").textContent = t.ZeroVramActive ? "0% GPU" : (isPaused ? "Paused" : `${Math.round(t.CurrentFps || 0)} FPS`);
    $("factGpuNote").textContent = t.ActiveReason
      ? t.ActiveReason
      : (t.ZeroVramActive ? "Đã hóa ảnh tĩnh · Click để chạy lại" : "D3D11 DXVA · Click để đóng băng ảnh tĩnh");

    $("factCasVal").textContent = t.AutoSharpenActive
      ? `${Math.round((t.EffectiveSharpenStrength || 0) * 100)}% ON`
      : (state.config?.Sharpen?.Mode === "Off" ? "Off" : "Auto");
    $("factCasNote").textContent = t.NativeWidth && t.NativeHeight
      ? `Nguồn ${t.NativeWidth}×${t.NativeHeight}${t.IsBelow2K ? " (<2K)" : " (≥2K)"}`
      : "AMD FidelityFX CAS + Catmull-Rom";

    const libCount = state.config?.Library?.length || 0;
    $("factLibVal").textContent = String(libCount).padStart(2, "0");
    $("factLibNote").textContent = t.OnBattery
      ? `Pin ${t.BatteryPercent}% · Kéo thả media vào đây`
      : `Sạc AC (${t.BatteryPercent}%) · Kéo thả media vào đây`;

    const badge = $("navCasBadge");
    badge.classList.toggle("active-glow", !!t.AutoSharpenActive);
    badge.textContent = t.AutoSharpenActive ? "ON" : "CAS";

    const banner = $("casLiveBanner");
    if (t.AutoSharpenActive) {
      banner.className = "status-tag";
      banner.textContent = `CAS ACTIVE: ${t.NativeWidth}×${t.NativeHeight} → 2K CRISP (${Math.round(t.EffectiveSharpenStrength * 100)}%)`;
    } else {
      banner.className = "status-tag off";
      banner.textContent = t.ActiveType === "Shader"
        ? "SHADER 4K NATIVE"
        : (t.IsBelow2K ? "AUTO-SHARPEN: OFF" : `NATIVE ${t.NativeWidth || 0}×${t.NativeHeight || 0} (≥2K)`);
    }

    $("batteryStatusHint").textContent = t.OnBattery
      ? `Đang chạy Pin (${t.BatteryPercent}%)`
      : `Đang cắm sạc AC (${t.BatteryPercent}%)`;

    $("audioMeterFill").style.width = `${Math.min(100, Math.round((t.AudioLevel || 0) * 100))}%`;
    $("diagAttach").textContent = t.DesktopAttachMode || "--";
    $("diagRam").textContent = `${t.PrivateRamMb.toFixed(1)} MB Private / ${t.WorkingSetMb.toFixed(1)} MB WS`;

    if (t.NativeWidth > 0 && t.NativeHeight > 0) $("inspRes").textContent = `${t.NativeWidth}×${t.NativeHeight}`;
    $("inspCasBadge").classList.toggle("hidden", !t.AutoSharpenActive);
  }

  function renderLibrary() {
    const grid = $("wallpaperGrid");
    if (!state.config) return;
    const lib = state.config.Library || [];
    const activeId = state.config.ActiveWallpaperId;

    const filtered = lib.filter((it) => {
      if (activeFilter === "favorite" && !it.Favorite) return false;
      if (activeFilter === "below2k" && !isItemBelow2K(it)) return false;
      if (["Video", "Image", "Gif", "Shader"].includes(activeFilter) && it.Type !== activeFilter) return false;
      if (searchTerm) {
        const q = normalize(searchTerm);
        const hay = normalize(`${it.Title || ""} ${it.Tags || ""} ${it.Type || ""}`);
        if (!hay.includes(q)) return false;
      }
      return true;
    });

    grid.innerHTML = "";
    filtered.forEach((it) => {
      const card = document.createElement("div");
      card.className = "wp-card" + (it.Id === activeId ? " active" : "") + (it.Favorite ? " has-fav" : "");

      const thumbUrl = toCacheUrl(it.ThumbnailPath);
      const below2k = isItemBelow2K(it);
      const resLabel = it.NativeWidth && it.NativeHeight ? `${it.NativeWidth}×${it.NativeHeight}` : (it.Type === "Shader" ? "4K GPU" : it.Type);

      card.innerHTML = `
        <div class="wp-thumb-wrap">
          ${thumbUrl ? `<img src="${thumbUrl}" loading="lazy" />` : `<div class="wp-thumb-placeholder">◈</div>`}
          <div class="wp-top-badges">
            <span class="pill-mini">${it.Type.toUpperCase()}</span>
            <span class="pill-mini">${resLabel}</span>
            ${below2k && !it.Upscaled2KPath ? `<span class="pill-mini pill-cas">AUTO CAS</span>` : ""}
            ${it.Upscaled2KPath ? `<span class="pill-mini pill-up">2K+ UP</span>` : ""}
          </div>
          <div class="wp-actions">
            <button type="button" class="wp-act-btn ${it.Favorite ? "fav-on" : ""}" data-act="fav" title="Yêu thích">♥</button>
            ${it.Source !== "Builtin" ? `<button type="button" class="wp-act-btn" data-act="del" title="Xóa">✕</button>` : ""}
          </div>
        </div>
        <div class="wp-info">
          <div class="wp-title">${escapeHtml(it.Title || it.Id)}</div>
          <div class="wp-sub">
            <span>${it.Source || "Local"}</span>
            <span>${it.DurationSec ? Math.round(it.DurationSec) + "s" : (it.Tags ? it.Tags.split(",")[0] : "")}</span>
          </div>
        </div>
      `;

      card.addEventListener("click", async (ev) => {
        const btn = ev.target.closest("button");
        if (btn) {
          ev.stopPropagation();
          const act = btn.getAttribute("data-act");
          if (act === "fav") {
            const r = await bridgeCall("toggle_favorite", { id: it.Id });
            if (r.ok) { state.config.Library = JSON.parse(r.data); renderLibrary(); }
          } else if (act === "del") {
            const r = await bridgeCall("delete_wallpaper", { id: it.Id });
            if (r.ok) { state.config.Library = JSON.parse(r.data); renderLibrary(); renderInspector(); }
          }
          return;
        }
        await selectWallpaperById(it.Id, it.Title);
      });

      const thumbWrap = card.querySelector(".wp-thumb-wrap");
      attachHoverVideoPreview(card, thumbWrap, it);

      grid.appendChild(card);
    });
  }

  async function selectWallpaperById(id, title) {
    state.config.ActiveWallpaperId = id;
    renderLibrary();
    renderInspector();
    const r = await bridgeCall("select_wallpaper", { id });
    if (r.ok && r.data) { state.telemetry = JSON.parse(r.data); renderTelemetry(); }
    showToast("Đã áp dụng: " + (title || id));
  }

  function renderInspector() {
    if (!state.config) return;
    const it = (state.config.Library || []).find((x) => x.Id === state.config.ActiveWallpaperId) || state.config.Library[0];
    if (!it) return;

    const thumbUrl = toCacheUrl(it.ThumbnailPath);
    if (thumbUrl) {
      $("inspThumb").src = thumbUrl;
      $("cmpBefore").src = thumbUrl;
      $("cmpAfter").src = thumbUrl;
      $("zoomImg").src = thumbUrl;
    }

    // Format Featured Title with giahuy editorial italic last word!
    const words = String(it.Title || it.Id).trim().split(/\s+/);
    if (words.length > 1) {
      const last = words.pop();
      $("inspTitleHeading").innerHTML = `${escapeHtml(words.join(" "))} <em class="float-text float-secondary">${escapeHtml(last)}</em>`;
    } else {
      $("inspTitleHeading").innerHTML = `<em class="float-text float-secondary">${escapeHtml(words[0] || "AuraWall")}</em>`;
    }

    $("zoomTitle").textContent = it.Title || it.Id;
    $("inspType").textContent = (it.Type || "").toUpperCase();
    $("inspRes").textContent = it.NativeWidth && it.NativeHeight ? `${it.NativeWidth}×${it.NativeHeight}` : "4K GPU";
    $("inspMeta").textContent = it.FilePath ? it.FilePath : `Built-in 4K Procedural HLSL Shader (${it.ShaderPreset})`;

    const showUp = it.Type === "Image" && isItemBelow2K(it);
    $("btnUpscale2KHero").classList.toggle("hidden", !showUp);
    $("btnUpscale4KHero").classList.toggle("hidden", !showUp);

    // Re-wire hover-to-play video preview on #01 Featured Preview card too!
    const featWrap = $("btnPreviewZoom")?.parentElement;
    if (featWrap) {
      if (featWrap._hoverAbort) featWrap._hoverAbort.abort();
      const ac = new AbortController();
      featWrap._hoverAbort = ac;
      if (it.Type === "Video" || it.Type === "Gif") {
        let timer = null, vid = null, pill = null, bar = null;
        const cleanup = () => {
          clearTimeout(timer);
          featWrap.classList.remove("is-previewing");
          if (vid) { try { vid.pause(); vid.removeAttribute("src"); vid.load(); } catch {} vid.remove(); vid = null; }
          if (pill) { pill.remove(); pill = null; }
          if (bar) { bar.remove(); bar = null; }
        };
        ac.signal.addEventListener("abort", cleanup);
        featWrap.addEventListener("pointerenter", () => {
          const u = mediaPreviewUrl(it.Id);
          if (!u) return;
          clearTimeout(timer);
          timer = setTimeout(() => {
            const target = $("btnPreviewZoom");
            pill = document.createElement("span");
            pill.className = "wp-preview-pill";
            pill.innerHTML = `<span class="dot-live"></span><span>PREVIEW</span>`;
            featWrap.appendChild(pill);
            if (it.Type === "Video") {
              bar = document.createElement("span");
              bar.className = "wp-preview-bar";
              bar.innerHTML = `<i></i>`;
              target.appendChild(bar);
              vid = document.createElement("video");
              vid.className = "wp-hover-video";
              vid.muted = true; vid.loop = true; vid.playsInline = true; vid.preload = "metadata"; vid.src = u;
              vid.addEventListener("playing", () => { if (vid) vid.classList.add("is-playing"); featWrap.classList.add("is-previewing"); });
              vid.addEventListener("timeupdate", () => { if (vid && bar && vid.duration > 0) bar.firstChild.style.width = `${Math.min(100, (vid.currentTime / vid.duration) * 100).toFixed(1)}%`; });
              target.appendChild(vid);
              const pr = vid.play(); if (pr && pr.catch) pr.catch(() => {});
            } else {
              vid = document.createElement("img");
              vid.className = "wp-hover-video"; vid.src = u;
              vid.onload = () => { if (vid) vid.classList.add("is-playing"); featWrap.classList.add("is-previewing"); };
              target.appendChild(vid);
            }
          }, 110);
        }, { signal: ac.signal });
        featWrap.addEventListener("pointerleave", cleanup, { signal: ac.signal });
      }
    }
  }

  function renderBelow2KList() {
    const box = $("below2kList");
    if (!state.config) return;
    const imgs = (state.config.Library || []).filter((x) => x.Type === "Image" && isItemBelow2K(x));
    if (imgs.length === 0) {
      box.innerHTML = `<div class="muted">Chưa có ảnh tĩnh dưới 2K. Thêm ảnh 720p/1080p để nâng cấp 2K/4K tại đây (Video dưới 2K được làm nét tự động trên GPU thời gian thực!).</div>`;
      return;
    }
    box.innerHTML = "";
    imgs.forEach((it) => {
      const row = document.createElement("div");
      row.className = "list-row";
      row.innerHTML = `
        <div><strong>${escapeHtml(it.Title)}</strong><small>${it.NativeWidth}×${it.NativeHeight}${it.Upscaled2KPath ? " · Đã có bản 2K/4K" : ""}</small></div>
        <div class="toolbar">
          <button type="button" class="button button-primary" style="min-height:31px;padding:0 11px;" data-tier="2k">2K</button>
          <button type="button" class="button button-secondary" style="min-height:31px;padding:0 11px;" data-tier="4k">4K</button>
        </div>
      `;
      row.querySelectorAll("button").forEach((b) => {
        b.addEventListener("click", () => runUpscale(it.Id, b.getAttribute("data-tier")));
      });
      box.appendChild(row);
    });
  }

  async function runUpscale(id, tier) {
    showToast(`Đang nâng cấp GPU 16-Tap + CAS lên ${tier.toUpperCase()}…`);
    const r = await bridgeCall("upscale_image", { id, tier });
    if (r.ok && r.data) {
      const parsed = JSON.parse(r.data);
      state.config.Library = parsed.library;
      renderLibrary(); renderInspector(); renderBelow2KList();
      showToast(`Đã nâng cấp ${tier.toUpperCase()} sắc nét thành công!`);
    } else {
      showToast("Lỗi nâng cấp: " + (r.error || "Unknown"));
    }
  }

  function renderRules() {
    const box = $("rulesList");
    const rules = state.config?.GameMode?.CustomRules || [];
    box.innerHTML = "";
    rules.forEach((r, idx) => {
      const row = document.createElement("div");
      row.className = "list-row";
      row.innerHTML = `
        <div><strong>${escapeHtml(r.ProcessName)}</strong>${r.Note ? `<small>${escapeHtml(r.Note)}</small>` : ""}</div>
        <div class="toolbar">
          <span class="rule-tag ${r.Action === "Ignore" ? "ignore" : ""}">${escapeHtml(r.Action)}</span>
          <button type="button" class="wp-act-btn" title="Xóa">✕</button>
        </div>
      `;
      row.querySelector("button").addEventListener("click", () => {
        state.config.GameMode.CustomRules.splice(idx, 1);
        renderRules(); scheduleSaveConfig();
      });
      box.appendChild(row);
    });
  }

  function renderMonitors() {
    const box = $("monitorsList");
    const mons = state.telemetry?.Monitors || [];
    const lib = state.config?.Library || [];
    box.innerHTML = "";
    mons.forEach((m) => {
      const row = document.createElement("div");
      row.className = "list-row";
      const opts = lib.map((w) => `<option value="${w.Id}" ${w.Id === m.AssignedWallpaperId ? "selected" : ""}>${escapeHtml(w.Title)}</option>`).join("");
      row.innerHTML = `
        <div><strong>${escapeHtml(m.FriendlyName)}</strong><small>${m.Width}×${m.Height} (${m.DeviceName})</small></div>
        <select style="width:190px;">${opts}</select>
      `;
      row.querySelector("select").addEventListener("change", async (ev) => {
        const wid = ev.target.value;
        state.config.MonitorAssignments[m.DeviceName] = wid;
        await bridgeCall("select_wallpaper", { id: wid, monitor: m.DeviceName });
        showToast(`Đã gán cho ${m.FriendlyName}`);
      });
      box.appendChild(row);
    });
  }

  function renderScheduleDropdowns() {
    const lib = state.config?.Library || [];
    const pl = state.config?.Playlist;
    if (!pl) return;
    const fill = (id, val) => {
      $(id).innerHTML = lib.map((w) => `<option value="${w.Id}" ${w.Id === val ? "selected" : ""}>${escapeHtml(w.Title)}</option>`).join("");
    };
    fill("selMorning", pl.MorningId);
    fill("selAfternoon", pl.AfternoonId);
    fill("selEvening", pl.EveningId);
    fill("selNight", pl.NightId);
  }

  function syncControlsFromConfig() {
    const c = state.config;
    if (!c) return;
    $("selFillMode").value = c.Visual.FillMode || "Cover";
    $("rngSpeed").value = c.Visual.PlaybackSpeed; $("valSpeed").textContent = c.Visual.PlaybackSpeed.toFixed(2) + "x";
    $("rngVolume").value = c.Visual.Volume;
    $("chkMuted").checked = !!c.Visual.Muted;
    $("rngParallax").value = c.Visual.MouseParallax; $("valParallax").textContent = Math.round(c.Visual.MouseParallax * 100) + "%";
    $("chkBreathing").checked = !!c.Visual.BreathingMotion;

    $("rngBright").value = c.Visual.Brightness; $("valBright").textContent = Math.round(c.Visual.Brightness * 100) + "%";
    $("rngContrast").value = c.Visual.Contrast; $("valContrast").textContent = Math.round(c.Visual.Contrast * 100) + "%";
    $("rngSat").value = c.Visual.Saturation; $("valSat").textContent = Math.round(c.Visual.Saturation * 100) + "%";
    $("rngHue").value = c.Visual.HueShift; $("valHue").textContent = Math.round(c.Visual.HueShift) + "°";
    $("rngBlur").value = c.Visual.Blur; $("valBlur").textContent = Math.round(c.Visual.Blur * 100) + "%";
    $("rngVignette").value = c.Visual.Vignette; $("valVignette").textContent = Math.round(c.Visual.Vignette * 100) + "%";
    $("selParticles").value = c.Visual.ParticleType || "None";
    $("rngPartInt").value = c.Visual.ParticleIntensity; $("valPartInt").textContent = Math.round(c.Visual.ParticleIntensity * 100) + "%";
    $("selAudioViz").value = c.Visual.AudioVisualizer || "None";
    $("rngAudioSens").value = c.Visual.AudioSensitivity; $("valAudioSens").textContent = c.Visual.AudioSensitivity.toFixed(1) + "x";
    $("chkClock").checked = !!c.Visual.ShowClockOverlay;

    $("selSharpenMode").value = c.Sharpen.Mode || "AutoBelow2K";
    $("selSharpenThresh").value = `${c.Sharpen.ThresholdWidth}x${c.Sharpen.ThresholdHeight}`;
    $("rngCasStrength").value = c.Sharpen.Strength; $("valCasStrength").textContent = Math.round(c.Sharpen.Strength * 100) + "%";
    $("rngCasClarity").value = c.Sharpen.ClarityBoost; $("valCasClarity").textContent = Math.round(c.Sharpen.ClarityBoost * 100) + "%";
    $("chkBicubic").checked = !!c.Sharpen.BicubicUpscale;
    $("chkSplitDesktop").checked = !!c.Sharpen.SplitCompareDesktop;
    $("rngSplitPos").value = c.Sharpen.SplitPosition; $("valSplitPos").textContent = Math.round(c.Sharpen.SplitPosition * 100) + "%";

    $("chkGmEnabled").checked = !!c.GameMode.Enabled;
    $("chkZeroVram").checked = !!c.GameMode.ZeroVramFreeze;
    $("chkDetectFs").checked = !!c.GameMode.DetectFullscreen;
    $("chkDetectMax").checked = !!c.GameMode.DetectMaximized;
    $("chkBatteryFreeze").checked = !!c.GameMode.FreezeOnBattery;
    $("chkMuteOther").checked = !!c.GameMode.MuteWhenOtherAudio;
    $("rngResumeDelay").value = c.GameMode.ResumeDelayMs; $("valResumeDelay").textContent = (c.GameMode.ResumeDelayMs / 1000).toFixed(2) + "s";
    $("rngBatFps").value = c.GameMode.BatteryFpsCap; $("valBatFps").textContent = c.GameMode.BatteryFpsCap + " FPS";

    $("selMonitorLayout").value = c.MonitorLayout || "PerMonitor";
    $("rngTargetFps").value = c.TargetFps; $("valTargetFps").textContent = c.TargetFps + " FPS";
    $("chkStartup").checked = !!c.StartWithWindows;
    $("chkPlEnabled").checked = !!c.Playlist.Enabled;
    $("selPlMode").value = c.Playlist.Mode || "Interval";
    $("rngPlInterval").value = c.Playlist.IntervalMinutes; $("valPlInterval").textContent = c.Playlist.IntervalMinutes + " phút";
    $("chkPlShuffle").checked = !!c.Playlist.Shuffle;
    togglePlBoxes();
  }

  function togglePlBoxes() {
    const isTod = $("selPlMode").value === "TimeOfDay";
    $("plIntervalBox").classList.toggle("hidden", isTod);
    $("plScheduleBox").classList.toggle("hidden", !isTod);
  }

  // Command Palette (Ctrl+K) with Vietnamese diacritic-insensitive search
  const normalize = (s) => String(s || "").normalize("NFD").replace(/[\u0300-\u036f]/g, "").toLowerCase().replaceAll("đ", "d");

  function buildPaletteItems() {
    const actions = [
      { title: "Đóng băng thành Ảnh tĩnh (0% GPU)", desc: "Bật / tắt Zero-VRAM Game Mode Freeze ngay", type: "Action", keys: "freeze game mode anh tinh gpu", run: () => toggleFreeze() },
      { title: "Thêm Video / Ảnh vào thư viện", desc: "Mở hộp thoại chọn file media từ máy", type: "Action", keys: "import them video anh media", run: () => triggerImport() },
      { title: "Quét Steam Wallpaper Engine Workshop", desc: "Tự tìm & nhập hình nền từ thư mục Steam 431960", type: "Action", keys: "steam workshop scan quet", run: () => triggerWorkshop() },
      { title: "Mở cấu hình Làm nét <2K (AMD CAS)", desc: "Chỉnh độ sắc nét, Bicubic và thanh so sánh Desktop", type: "Tab", keys: "cas sharpen lam net 2k upscale", run: () => switchTab("sharpen") },
      { title: "Mở Game Mode & Quy tắc ứng dụng", desc: "Quản lý danh sách game, pin laptop, whitelist", type: "Tab", keys: "game mode pin battery rules", run: () => switchTab("gamemode") },
      { title: "Mở Hiệu ứng hạt & Sóng nhạc WASAPI", desc: "Mưa, tuyết, hoa anh đào, sóng nhạc 32-Band", type: "Tab", keys: "effect hieu ung audio mua tuyet sakura", run: () => switchTab("effects") },
      { title: "Đổi giao diện Sáng / Tối Navy", desc: "Chuyển đổi giữa Navy Dark & Editorial Light", type: "Theme", keys: "theme sang toi dark light", run: () => { applyTheme(!isDark); showToast(isDark ? "Đã chuyển Navy Dark" : "Đã chuyển Editorial Light"); } },
      { title: "Dọn RAM Engine ngay", desc: "Giải phóng bộ nhớ đệm không dùng", type: "Action", keys: "ram trim memory don ram", run: () => triggerTrimRam() }
    ];
    const walls = (state.config?.Library || []).map((w) => ({
      title: w.Title || w.Id,
      desc: `${w.Type} · ${w.NativeWidth || 3840}×${w.NativeHeight || 2160} · ${w.Source || "Local"}`,
      type: w.Type,
      keys: `${w.Title} ${w.Tags} ${w.Type}`,
      run: () => selectWallpaperById(w.Id, w.Title)
    }));
    return [...walls, ...actions];
  }

  function renderPaletteResults() {
    const q = normalize($("paletteInput").value).trim();
    const terms = q ? q.split(/\s+/) : [];
    const all = buildPaletteItems();
    paletteMatches = all.filter((it) => terms.every((t) => normalize(`${it.title} ${it.desc} ${it.keys}`).includes(t)));
    if (paletteIdx >= paletteMatches.length) paletteIdx = 0;

    const list = $("paletteResults");
    list.innerHTML = "";
    if (!paletteMatches.length) {
      list.innerHTML = `<div class="muted" style="padding:14px 6px;">Không tìm thấy kết quả phù hợp.</div>`;
      return;
    }
    paletteMatches.forEach((it, i) => {
      const btn = document.createElement("button");
      btn.type = "button";
      btn.className = "palette-result" + (i === paletteIdx ? " is-selected" : "");
      btn.innerHTML = `
        <span class="palette-icon">${it.type === "Action" ? "⚡" : (it.type === "Tab" ? "◈" : "✦")}</span>
        <span><strong>${escapeHtml(it.title)}</strong><small>${escapeHtml(it.desc)}</small></span>
        <span class="palette-type">${escapeHtml(it.type)}</span>
      `;
      btn.addEventListener("pointerenter", () => {
        paletteIdx = i;
        list.querySelectorAll(".palette-result").forEach((el, k) => el.classList.toggle("is-selected", k === i));
      });
      btn.addEventListener("click", () => {
        $("paletteDialog").close();
        it.run();
      });
      list.appendChild(btn);
    });
  }

  function openPalette() {
    closePopover();
    const dlg = $("paletteDialog");
    if (!dlg.open) dlg.showModal();
    $("paletteInput").value = "";
    paletteIdx = 0;
    renderPaletteResults();
    setTimeout(() => $("paletteInput").focus(), 30);
  }

  function closePopover() {
    $("workspacePopover").classList.add("hidden");
    $("btnWorkspaceMenu").setAttribute("aria-expanded", "false");
  }

  // Reusable Actions
  async function triggerImport() {
    const r = await bridgeCall("pick_files");
    if (r.ok && r.data && !r.data.includes("cancelled")) {
      await loadFullState();
      showToast("Đã thêm hình nền vào thư viện!");
    }
  }
  async function triggerWorkshop() {
    showToast("Đang quét Steam Wallpaper Engine Workshop…");
    const r = await bridgeCall("scan_workshop");
    if (r.ok && r.data) {
      const d = JSON.parse(r.data);
      state.config.Library = d.library;
      renderLibrary(); renderBelow2KList();
      showToast(d.importedCount > 0 ? `Đã nhập ${d.importedCount} hình nền Workshop!` : "Không tìm thấy mục Workshop mới.");
    }
  }
  async function toggleFreeze() {
    const r = await bridgeCall("toggle_manual_freeze");
    if (r.ok && r.data) { state.telemetry = JSON.parse(r.data); renderTelemetry(); }
  }
  async function triggerTrimRam() {
    const r = await bridgeCall("trim_memory");
    if (r.ok && r.data) { state.telemetry = JSON.parse(r.data); renderTelemetry(); showToast("Đã tối ưu bộ nhớ RAM Engine!"); }
  }

  function escapeHtml(s) {
    return String(s || "").replace(/[&<>"']/g, (m) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[m]));
  }

  function wireEvents() {
    // Sliding Nav Tabs + Ghost Hover Pill
    const nav = $("mainNav");
    const ghost = $("navGhostPill");
    nav.querySelectorAll(".nav-tab").forEach((btn) => {
      btn.addEventListener("click", () => switchTab(btn.getAttribute("data-tab")));
      btn.addEventListener("pointerenter", () => {
        if (btn.getAttribute("aria-current") === "page") {
          ghost.classList.remove("visible");
          return;
        }
        positionNavPill(ghost, btn);
        ghost.classList.add("visible");
      });
    });
    nav.addEventListener("pointerleave", () => ghost.classList.remove("visible"));
    window.addEventListener("resize", () => {
      const cur = document.querySelector(`.nav-tab[data-tab="${activeTab}"]`);
      positionNavPill($("navSelectedPill"), cur, true);
      positionFilterPill(true);
    });

    $("brandHome").addEventListener("click", () => switchTab("library"));

    // Workspace Popover
    $("btnWorkspaceMenu").addEventListener("click", (e) => {
      e.stopPropagation();
      const pop = $("workspacePopover");
      const open = pop.classList.contains("hidden");
      pop.classList.toggle("hidden", !open);
      $("btnWorkspaceMenu").setAttribute("aria-expanded", String(open));
    });
    document.addEventListener("pointerdown", (e) => {
      if (!$("chromeHeader").contains(e.target)) closePopover();
    });

    $("popWorkshop").addEventListener("click", () => { closePopover(); triggerWorkshop(); });
    $("popReattach").addEventListener("click", async () => { closePopover(); await bridgeCall("reattach_desktop"); showToast("Đã gắn lại lớp Desktop!"); });
    $("popTrimRam").addEventListener("click", () => { closePopover(); triggerTrimRam(); });
    $("popOpenData").addEventListener("click", () => { closePopover(); bridgeCall("open_cache_folder"); });
    $("popTheme").addEventListener("click", () => { closePopover(); applyTheme(!isDark); });
    $("popFloatToggle").addEventListener("click", () => { closePopover(); applyFloatPaused(!floatPaused); });
    $("popLang").addEventListener("click", () => {
      closePopover();
      if (!state.config) return;
      state.config.Language = state.config.Language === "en" ? "vi" : "en";
      applyI18n(state.config.Language);
      scheduleSaveConfig();
    });
    $("popQuitAll").addEventListener("click", () => bridgeCall("quit_all"));

    // Header & Hero Quick Actions
    $("btnThemeQuick").addEventListener("click", () => applyTheme(!isDark));
    $("btnImport").addEventListener("click", triggerImport);
    $("btnWorkshopHero").addEventListener("click", triggerWorkshop);
    $("btnQuickFreeze").addEventListener("click", toggleFreeze);
    $("btnTestFreeze").addEventListener("click", toggleFreeze);
    $("btnQuickPause").addEventListener("click", async () => {
      const r = await bridgeCall("toggle_pause");
      if (r.ok && r.data) { state.telemetry = JSON.parse(r.data); renderTelemetry(); }
    });
    $("btnNextWall").addEventListener("click", async () => {
      await bridgeCall("next_wallpaper");
      setTimeout(loadFullState, 240);
    });
    $("statusPillBtn").addEventListener("click", triggerTrimRam);

    // Floating Stickers Interactive Clicks
    $("stkFreeze").addEventListener("click", toggleFreeze);
    $("stkCas").addEventListener("click", () => switchTab("sharpen"));
    $("stkRam").addEventListener("click", triggerTrimRam);

    // 4 KPI Bento Fact Clicks
    $("factRamBtn").addEventListener("click", triggerTrimRam);
    $("factGpuBtn").addEventListener("click", toggleFreeze);
    $("factCasBtn").addEventListener("click", () => switchTab("sharpen"));
    $("factLibBtn").addEventListener("click", triggerImport);

    // Featured Preview Actions & Zoom Modal
    $("btnJumpSharpen").addEventListener("click", () => switchTab("sharpen"));
    $("btnUpscale2KHero").addEventListener("click", () => runUpscale(state.config.ActiveWallpaperId, "2k"));
    $("btnUpscale4KHero").addEventListener("click", () => runUpscale(state.config.ActiveWallpaperId, "4k"));
    const openZoom = () => { if ($("zoomImg").src) $("zoomDialog").showModal(); };
    $("btnPreviewZoom").addEventListener("click", openZoom);
    $("btnZoomIcon").addEventListener("click", openZoom);
    $("btnCloseZoom").addEventListener("click", () => $("zoomDialog").close());
    $("zoomDialog").addEventListener("click", (e) => { if (e.target === $("zoomDialog")) $("zoomDialog").close(); });

    // Command Palette Modal & Ctrl+K
    $("btnOpenPalette").addEventListener("click", openPalette);
    $("btnClosePalette").addEventListener("click", () => $("paletteDialog").close());
    $("paletteDialog").addEventListener("click", (e) => { if (e.target === $("paletteDialog")) $("paletteDialog").close(); });
    $("paletteInput").addEventListener("input", () => { paletteIdx = 0; renderPaletteResults(); });
    $("paletteInput").addEventListener("keydown", (e) => {
      if (!paletteMatches.length) return;
      if (e.key === "ArrowDown" || e.key === "ArrowUp") {
        e.preventDefault();
        paletteIdx = (paletteIdx + (e.key === "ArrowDown" ? 1 : paletteMatches.length - 1)) % paletteMatches.length;
        renderPaletteResults();
      } else if (e.key === "Enter") {
        e.preventDefault();
        const item = paletteMatches[paletteIdx];
        $("paletteDialog").close();
        if (item) item.run();
      }
    });
    document.addEventListener("keydown", (e) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "k") {
        e.preventDefault();
        openPalette();
      }
    });

    // Sliding Library Filter Chips
    $("filterChips").addEventListener("click", (e) => {
      const ch = e.target.closest(".filter-chip");
      if (!ch) return;
      $("filterChips").querySelectorAll(".filter-chip").forEach((x) => x.classList.remove("active"));
      ch.classList.add("active");
      activeFilter = ch.getAttribute("data-filter");
      positionFilterPill();
      renderLibrary();
    });
    $("searchInput").addEventListener("input", (e) => { searchTerm = e.target.value; renderLibrary(); });

    // Generic Form Bindings
    const bindRange = (id, setter, fmtId, fmtFn) => {
      $(id).addEventListener("input", (e) => {
        const v = parseFloat(e.target.value);
        setter(v);
        if (fmtId) $(fmtId).textContent = fmtFn(v);
        scheduleSaveConfig();
      });
    };
    const bindCheck = (id, setter) => $(id).addEventListener("change", (e) => { setter(e.target.checked); scheduleSaveConfig(); });
    const bindSel = (id, setter) => $(id).addEventListener("change", (e) => { setter(e.target.value); scheduleSaveConfig(); });

    bindSel("selFillMode", (v) => state.config.Visual.FillMode = v);
    bindRange("rngSpeed", (v) => state.config.Visual.PlaybackSpeed = v, "valSpeed", (v) => v.toFixed(2) + "x");
    bindRange("rngVolume", (v) => { state.config.Visual.Volume = v; if (v > 0 && state.config.Visual.Muted) { state.config.Visual.Muted = false; $("chkMuted").checked = false; } });
    bindCheck("chkMuted", (v) => state.config.Visual.Muted = v);
    bindRange("rngParallax", (v) => state.config.Visual.MouseParallax = v, "valParallax", (v) => Math.round(v * 100) + "%");
    bindCheck("chkBreathing", (v) => state.config.Visual.BreathingMotion = v);

    // Sharpen
    bindSel("selSharpenMode", (v) => state.config.Sharpen.Mode = v);
    $("selSharpenThresh").addEventListener("change", (e) => {
      const [w, h] = e.target.value.split("x").map(Number);
      state.config.Sharpen.ThresholdWidth = w;
      state.config.Sharpen.ThresholdHeight = h;
      renderLibrary(); renderBelow2KList(); scheduleSaveConfig();
    });
    bindRange("rngCasStrength", (v) => {
      state.config.Sharpen.Strength = v;
      $("cmpAfter").style.filter = `contrast(${(1.0 + v * 0.18).toFixed(2)}) saturate(${(1.0 + v * 0.08).toFixed(2)})`;
    }, "valCasStrength", (v) => Math.round(v * 100) + "%");
    bindRange("rngCasClarity", (v) => state.config.Sharpen.ClarityBoost = v, "valCasClarity", (v) => Math.round(v * 100) + "%");
    bindCheck("chkBicubic", (v) => state.config.Sharpen.BicubicUpscale = v);
    bindCheck("chkSplitDesktop", (v) => state.config.Sharpen.SplitCompareDesktop = v);
    bindRange("rngSplitPos", (v) => state.config.Sharpen.SplitPosition = v, "valSplitPos", (v) => Math.round(v * 100) + "%");

    // Interactive Compare Divider
    const stage = $("compareStage");
    let dragging = false;
    const setCmp = (cx) => {
      const r = stage.getBoundingClientRect();
      const pct = Math.max(5, Math.min(95, ((cx - r.left) / r.width) * 100));
      $("cmpBeforeWrap").style.width = pct + "%";
      $("cmpDivider").style.left = pct + "%";
      if (state.config && state.config.Sharpen.SplitCompareDesktop) {
        state.config.Sharpen.SplitPosition = pct / 100;
        $("rngSplitPos").value = (pct / 100).toFixed(2);
        $("valSplitPos").textContent = Math.round(pct) + "%";
        scheduleSaveConfig();
      }
    };
    stage.addEventListener("mousedown", (e) => { dragging = true; setCmp(e.clientX); });
    window.addEventListener("mousemove", (e) => { if (dragging) setCmp(e.clientX); });
    window.addEventListener("mouseup", () => { dragging = false; });

    // Game Mode
    bindCheck("chkGmEnabled", (v) => state.config.GameMode.Enabled = v);
    bindCheck("chkZeroVram", (v) => state.config.GameMode.ZeroVramFreeze = v);
    bindCheck("chkDetectFs", (v) => state.config.GameMode.DetectFullscreen = v);
    bindCheck("chkDetectMax", (v) => state.config.GameMode.DetectMaximized = v);
    bindCheck("chkBatteryFreeze", (v) => state.config.GameMode.FreezeOnBattery = v);
    bindCheck("chkMuteOther", (v) => state.config.GameMode.MuteWhenOtherAudio = v);
    bindRange("rngResumeDelay", (v) => state.config.GameMode.ResumeDelayMs = Math.round(v), "valResumeDelay", (v) => (v / 1000).toFixed(2) + "s");
    bindRange("rngBatFps", (v) => state.config.GameMode.BatteryFpsCap = Math.round(v), "valBatFps", (v) => Math.round(v) + " FPS");
    $("btnAddRule").addEventListener("click", () => {
      const p = $("inpRuleProc").value.trim().replace(/\.exe$/i, "");
      if (!p) return;
      state.config.GameMode.CustomRules.unshift({ ProcessName: p, Action: $("selRuleAction").value, Note: "Custom" });
      $("inpRuleProc").value = "";
      renderRules(); scheduleSaveConfig();
    });

    // FX & Audio
    bindRange("rngBright", (v) => state.config.Visual.Brightness = v, "valBright", (v) => Math.round(v * 100) + "%");
    bindRange("rngContrast", (v) => state.config.Visual.Contrast = v, "valContrast", (v) => Math.round(v * 100) + "%");
    bindRange("rngSat", (v) => state.config.Visual.Saturation = v, "valSat", (v) => Math.round(v * 100) + "%");
    bindRange("rngHue", (v) => state.config.Visual.HueShift = v, "valHue", (v) => Math.round(v) + "°");
    bindRange("rngBlur", (v) => state.config.Visual.Blur = v, "valBlur", (v) => Math.round(v * 100) + "%");
    bindRange("rngVignette", (v) => state.config.Visual.Vignette = v, "valVignette", (v) => Math.round(v * 100) + "%");
    bindSel("selParticles", (v) => state.config.Visual.ParticleType = v);
    bindRange("rngPartInt", (v) => state.config.Visual.ParticleIntensity = v, "valPartInt", (v) => Math.round(v * 100) + "%");
    bindSel("selAudioViz", (v) => state.config.Visual.AudioVisualizer = v);
    bindRange("rngAudioSens", (v) => state.config.Visual.AudioSensitivity = v, "valAudioSens", (v) => v.toFixed(1) + "x");
    bindCheck("chkClock", (v) => state.config.Visual.ShowClockOverlay = v);
    $("btnResetFx").addEventListener("click", () => {
      Object.assign(state.config.Visual, { Brightness: 1.0, Contrast: 1.0, Saturation: 1.0, HueShift: 0.0, Blur: 0.0, Vignette: 0.08, ParticleType: "None", AudioVisualizer: "None" });
      syncControlsFromConfig(); scheduleSaveConfig();
      showToast("Đã khôi phục hiệu ứng mặc định.");
    });

    // System & Playlist
    bindSel("selMonitorLayout", (v) => state.config.MonitorLayout = v);
    bindRange("rngTargetFps", (v) => state.config.TargetFps = Math.round(v), "valTargetFps", (v) => Math.round(v) + " FPS");
    bindCheck("chkStartup", (v) => state.config.StartWithWindows = v);
    bindCheck("chkPlEnabled", (v) => state.config.Playlist.Enabled = v);
    $("selPlMode").addEventListener("change", (e) => { state.config.Playlist.Mode = e.target.value; togglePlBoxes(); scheduleSaveConfig(); });
    bindRange("rngPlInterval", (v) => state.config.Playlist.IntervalMinutes = Math.round(v), "valPlInterval", (v) => Math.round(v) + " phút");
    bindCheck("chkPlShuffle", (v) => state.config.Playlist.Shuffle = v);
    bindSel("selMorning", (v) => state.config.Playlist.MorningId = v);
    bindSel("selAfternoon", (v) => state.config.Playlist.AfternoonId = v);
    bindSel("selEvening", (v) => state.config.Playlist.EveningId = v);
    bindSel("selNight", (v) => state.config.Playlist.NightId = v);

    $("btnReattach").addEventListener("click", async () => { await bridgeCall("reattach_desktop"); showToast("Đã gắn lại lớp Desktop!"); });
    $("btnOpenData").addEventListener("click", () => bridgeCall("open_cache_folder"));
    $("btnQuitAll").addEventListener("click", () => bridgeCall("quit_all"));

    wireStickerParallax();
  }

  applyTheme(isDark, true);
  applyFloatPaused(floatPaused);
  wireEvents();
  loadFullState();
  setInterval(pollTelemetry, 1200);
})();
