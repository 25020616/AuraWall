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
  let activePreviewCleanup = null;

  function mediaPreviewUrl(itemId) {
    if (!itemId) return "";
    return `https://media.aurawall.local/item?id=${encodeURIComponent(itemId)}`;
  }

  // Real-time 60fps WebGL Shader Preview Engine for all 6 built-in 4K shaders!
  const SHADER_PRESET_IDS = { aurora: 0, cyberpunk: 1, nebula: 2, silk: 3, rainy: 4, starfield: 5 };
  const GL_VS = `attribute vec2 aPos; varying vec2 vUv; void main(){ vUv = aPos * 0.5 + 0.5; vUv.y = 1.0 - vUv.y; gl_Position = vec4(aPos, 0.0, 1.0); }`;
  const GL_FS = `
    precision mediump float;
    varying vec2 vUv;
    uniform float uTime;
    uniform vec2 uRes;
    uniform int uPreset;
    float hash21(vec2 p){ p = fract(p * vec2(127.1, 311.7)); p += dot(p, p + 34.5); return fract(p.x * p.y); }
    float noise(vec2 p){
      vec2 i = floor(p), f = fract(p); f = f * f * (3.0 - 2.0 * f);
      return mix(mix(hash21(i), hash21(i+vec2(1.0,0.0)), f.x), mix(hash21(i+vec2(0.0,1.0)), hash21(i+vec2(1.0,1.0)), f.x), f.y);
    }
    float fbm(vec2 p){
      float v = 0.0, a = 0.5; mat2 r = mat2(0.8, 0.6, -0.6, 0.8);
      for(int i=0;i<4;i++){ v += a * noise(p); p = r * p * 2.02; a *= 0.5; }
      return v;
    }
    vec3 rAurora(vec2 uv, float asp){
      vec2 p = vec2((uv.x - 0.5)*asp, 1.0 - uv.y);
      float h = 0.28; bool lake = p.y < h;
      vec2 sp = lake ? vec2(p.x + sin((h+(h-p.y))*40.0 + uTime*3.0)*0.008, h + (h-p.y)*1.15) : p;
      vec3 sky = mix(vec3(0.02,0.07,0.14), vec3(0.01,0.02,0.06), clamp((sp.y-h)*1.6,0.0,1.0));
      vec2 st = sp * 52.0; float sr = hash21(floor(st));
      if(sr > 0.94 && sp.y > h + 0.04){
        vec2 j = (vec2(fract(sr*19.3), fract(sr*57.1)) - 0.5)*0.7;
        sky += vec3(0.85,0.93,1.0) * smoothstep(0.16,0.01,length(fract(st)-0.5-j)) * (0.55+0.45*sin(uTime*3.5+sr*90.0));
      }
      vec3 au = vec3(0.0);
      for(int i=0;i<3;i++){
        float fi = float(i);
        float x = sp.x*(1.3+fi*0.35) + uTime*(0.24+fi*0.09);
        float w = sin(x*2.3 + sin(x*1.1 - uTime*0.8))*0.11 + fbm(vec2(x*1.5, uTime*0.3+fi))*0.18;
        float d = sp.y - (0.50 + fi*0.08 + w);
        float cur = exp(-abs(d)*(9.0-fi)) * smoothstep(-0.12,0.02,d) * smoothstep(0.45,0.0,d);
        float rays = 0.65 + 0.35*sin(sp.x*32.0 + fi*5.0 + uTime*1.4);
        vec3 rc = mix(vec3(0.08,0.95,0.58), mix(vec3(0.22,0.65,1.0), vec3(0.65,0.25,0.95), clamp(d*3.5+fi*0.2,0.0,1.0)), clamp(d*4.5+0.2,0.0,1.0));
        au += rc * cur * rays * 0.62;
      }
      vec3 c = sky + au;
      float m = h + 0.02 + fbm(vec2(p.x*3.2+1.5, 0.4))*0.14;
      if(!lake && p.y < m) c = vec3(0.01,0.02,0.04);
      if(lake) c *= 0.68;
      return clamp(c, 0.0, 1.0);
    }
    vec3 rCyber(vec2 uv, float asp){
      vec2 p = vec2((uv.x - 0.5)*asp, 1.0 - uv.y); float h = 0.44; vec3 c = vec3(0.0);
      if(p.y >= h){
        float ky = (p.y - h)/(1.0 - h);
        c = mix(vec3(0.95,0.18,0.55), vec3(0.04,0.02,0.14), pow(ky, 0.58));
        vec2 sunP = vec2(0.0, h + 0.19); float sr = 0.20; float d = length(p - sunP);
        if(d < sr){
          float sy = clamp((p.y - (sunP.y - sr))/(2.0*sr), 0.0, 1.0);
          vec3 sc = mix(vec3(1.0,0.12,0.48), vec3(1.0,0.88,0.24), sy);
          float cut = step(0.15, sy) * step(sin((p.y-h)*130.0 - uTime*5.0), mix(0.85,-0.65,sy));
          c = mix(c, sc, 1.0 - cut*(1.0 - smoothstep(0.55,0.85,sy)));
        }
        c += vec3(1.0,0.22,0.55)*exp(-d*5.5)*0.45;
        float ridge = h + (0.02 + 0.11*abs(sin(p.x*2.5))*fbm(vec2(p.x*4.5, 2.0)))*smoothstep(0.12,0.48,abs(p.x));
        if(p.y < ridge) c = vec3(0.03,0.015,0.08) + vec3(0.15,0.95,1.0)*smoothstep(0.012,0.0,ridge-p.y)*1.2;
      } else {
        float z = 0.28 / max(h - p.y, 0.012);
        float gx = p.x * z, gz = z - uTime * 3.8;
        float lx = smoothstep(0.08, 0.0, abs(fract(gx*0.85+0.5)-0.5));
        float lz = smoothstep(0.09, 0.0, abs(fract(gz*0.55+0.5)-0.5));
        float g = max(lx, lz) * exp(-z * 0.075);
        vec3 grd = mix(vec3(0.02,0.01,0.06), vec3(0.24,0.04,0.24), exp(-(h-p.y)*9.0));
        c = grd + mix(vec3(0.95,0.15,0.72), vec3(0.12,0.92,1.0), 0.5+0.5*sin(gx*0.4)) * g * 1.3;
      }
      return clamp(c + vec3(1.0,0.28,0.75)*exp(-abs(p.y-h)*32.0)*0.75, 0.0, 1.0);
    }
    vec3 rNebula(vec2 uv, float asp){
      vec2 p = vec2((uv.x - 0.5)*asp, uv.y - 0.5); float t = uTime * 0.22;
      vec2 q = vec2(fbm(p*2.2+vec2(t,-t*0.7)), fbm(p*2.2+vec2(4.2-t*0.5,1.8)));
      float f = fbm(p*2.6 + q*1.9 + vec2(t*0.5, t*0.3));
      float f2 = fbm(p*4.2 - q*1.3 - t*0.4);
      vec3 c = vec3(0.014,0.018,0.045);
      c = mix(c, vec3(0.28,0.09,0.54), smoothstep(0.18,0.65,f));
      c = mix(c, vec3(0.07,0.55,0.85), smoothstep(0.32,0.78,f2*q.x*1.75));
      c += vec3(1.0,0.36,0.62)*pow(smoothstep(0.45,0.92,f*q.y*1.65),1.8)*0.95;
      vec2 sp = (p + vec2(uTime*0.03, 0.0)) * 32.0; float r = hash21(floor(sp));
      if(r > 0.92){
        vec2 off = (vec2(fract(r*19.1), fract(r*47.3))-0.5)*0.6;
        c += vec3(0.85,0.92,1.0)*smoothstep(0.18,0.01,length(fract(sp)-0.5-off))*(0.6+0.4*sin(uTime*4.0+r*50.0));
      }
      return clamp(c, 0.0, 1.0);
    }
    vec3 rSilk(vec2 uv, float asp){
      vec2 p = vec2((uv.x - 0.5)*asp, uv.y - 0.5); float t = uTime * 0.65;
      for(int i=1;i<=4;i++){
        float fi = float(i);
        p.x += 0.32/fi * sin(fi*2.8*p.y + t + 0.4*fi);
        p.y += 0.28/fi * cos(fi*2.4*p.x - t*0.85 + 0.6*fi);
      }
      float w = sin(p.x*3.1 + p.y*2.6 + t*0.5);
      float sh = pow(0.5+0.5*sin(p.x*5.0 - p.y*4.0), 3.0);
      vec3 c = mix(vec3(0.03,0.05,0.12), vec3(0.06,0.54,0.78), 0.5+0.5*w);
      c = mix(c, vec3(0.46,0.18,0.78), smoothstep(-0.3,0.8,sin(p.y*3.0-t*0.4)));
      c = mix(c, vec3(0.88,0.34,0.62), sh*0.42);
      return clamp(c + vec3(0.65,0.88,1.0)*pow(sh,3.0)*0.32, 0.0, 1.0);
    }
    vec3 rRainy(vec2 uv, float asp){
      vec2 p = vec2(uv.x*asp, uv.y);
      vec3 bg = mix(vec3(0.04,0.06,0.14), vec3(0.02,0.025,0.06), uv.y);
      for(int i=0;i<10;i++){
        float fi = float(i);
        vec2 ctr = vec2(fract(sin(fi*78.23+1.2)*43758.5)*asp, 0.16+0.70*fract(sin(fi*19.91+0.5)*19432.1));
        ctr.x += sin(uTime*0.6+fi)*0.04;
        float rad = 0.09+0.11*fract(fi*0.43);
        float bk = smoothstep(rad, rad*0.38, length(p-ctr));
        vec3 bc = mod(fi,3.0)<0.5 ? vec3(1.0,0.52,0.22) : (mod(fi,3.0)<1.5 ? vec3(0.16,0.80,1.0) : vec3(0.95,0.28,0.68));
        bg += bc * bk * 0.42;
      }
      vec3 rf = vec3(0.0);
      for(int l=0;l<2;l++){
        float fl = float(l); vec2 st = p * vec2(8.5+fl*6.0, 2.2+fl*1.4);
        float cr = hash21(vec2(floor(st.x), fl*17.3));
        st.y -= uTime*(0.85+0.65*cr) + cr*14.0;
        vec2 id = floor(st), f = fract(st)-0.5; float rnd = hash21(id+fl*53.7);
        if(rnd > 0.44){
          float xo = (fract(rnd*29.1)-0.5)*0.48, yo = (fract(rnd*61.7)-0.5)*0.32;
          vec2 dp = vec2(f.x-xo, (f.y-yo)*2.2); float dr = smoothstep(0.22,0.06,length(dp));
          float hi = smoothstep(0.10,0.01,length(dp-vec2(-0.05,-0.07)))*dr;
          float tr = smoothstep(0.055,0.008,abs(f.x-xo))*smoothstep(yo,yo-0.48,f.y)*smoothstep(yo-0.55,yo-0.12,f.y)*0.25;
          rf += (bg*1.4 + vec3(0.45,0.78,1.0))*(dr*0.45 + tr) + vec3(0.95,0.98,1.0)*hi*0.75;
        }
      }
      return clamp(bg + rf, 0.0, 1.0);
    }
    vec3 rStarfield(vec2 uv, float asp){
      vec2 p = vec2((uv.x-0.5)*asp, uv.y-0.5);
      vec3 c = mix(vec3(0.025,0.035,0.075), vec3(0.07,0.04,0.12), uv.y);
      c += vec3(0.15,0.35,0.65)*exp(-abs(p.x*0.7+p.y*0.9-0.15*sin(uTime*0.8))*4.5)*0.38;
      for(int l=0;l<3;l++){
        float fl = float(l); vec2 st = p*(3.8+fl*3.0) + vec2(uTime*(0.28+fl*0.12), -uTime*(0.2+fl*0.09));
        vec2 id = floor(st), f = fract(st)-0.5; float r = hash21(id+fl*27.3);
        if(r > 0.50){
          vec2 off = vec2(sin(uTime*1.2+r*20.0), cos(uTime*1.1+r*31.0))*0.24;
          float rad = 0.12+0.15*fract(r*7.1);
          vec3 oc = mix(vec3(0.28,0.85,1.0), vec3(0.95,0.55,0.88), fract(r*13.7));
          c += oc * smoothstep(rad, rad*0.12, length(f-off)) * (0.42-fl*0.08);
        }
      }
      return clamp(c, 0.0, 1.0);
    }
    void main(){
      float asp = uRes.x / max(uRes.y, 1.0);
      vec3 col = (uPreset==0) ? rAurora(vUv, asp)
               : (uPreset==1) ? rCyber(vUv, asp)
               : (uPreset==2) ? rNebula(vUv, asp)
               : (uPreset==3) ? rSilk(vUv, asp)
               : (uPreset==4) ? rRainy(vUv, asp)
               : rStarfield(vUv, asp);
      gl_FragColor = vec4(col, 1.0);
    }
  `;

  function startWebGLShaderPreview(mountEl, presetName, onReady) {
    const canvas = document.createElement("canvas");
    canvas.className = "wp-hover-video";
    canvas.width = 420;
    canvas.height = 236;
    mountEl.appendChild(canvas);

    const gl = canvas.getContext("webgl", { alpha: false, antialias: false, preserveDrawingBuffer: false });
    if (!gl) { canvas.remove(); return () => {}; }

    const compile = (type, src) => {
      const sh = gl.createShader(type);
      gl.shaderSource(sh, src);
      gl.compileShader(sh);
      return sh;
    };
    const prog = gl.createProgram();
    gl.attachShader(prog, compile(gl.VERTEX_SHADER, GL_VS));
    gl.attachShader(prog, compile(gl.FRAGMENT_SHADER, GL_FS));
    gl.linkProgram(prog);
    gl.useProgram(prog);

    const buf = gl.createBuffer();
    gl.bindBuffer(gl.ARRAY_BUFFER, buf);
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1,-1, 1,-1, -1,1, 1,1]), gl.STATIC_DRAW);
    const loc = gl.getAttribLocation(prog, "aPos");
    gl.enableVertexAttribArray(loc);
    gl.vertexAttribPointer(loc, 2, gl.FLOAT, false, 0, 0);

    const uTime = gl.getUniformLocation(prog, "uTime");
    const uRes = gl.getUniformLocation(prog, "uRes");
    const uPreset = gl.getUniformLocation(prog, "uPreset");
    const presetId = SHADER_PRESET_IDS[(presetName || "").toLowerCase()] ?? 0;

    let rafId = 0;
    let alive = true;
    const t0 = performance.now();
    let shown = false;

    const frame = (now) => {
      if (!alive) return;
      gl.viewport(0, 0, canvas.width, canvas.height);
      gl.uniform1f(uTime, (now - t0) * 0.001 + 2.4);
      gl.uniform2f(uRes, canvas.width, canvas.height);
      gl.uniform1i(uPreset, presetId);
      gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
      if (!shown) {
        shown = true;
        canvas.classList.add("is-playing");
        if (onReady) onReady();
      }
      rafId = requestAnimationFrame(frame);
    };
    rafId = requestAnimationFrame(frame);

    return () => {
      alive = false;
      cancelAnimationFrame(rafId);
      try { gl.getExtension("WEBGL_lose_context")?.loseContext(); } catch {}
      canvas.remove();
    };
  }

  // Smooth zero-bloat hover-to-play live preview for ALL wallpaper types (Video, Shader 4K, GIF, Image)!
  function attachHoverVideoPreview(containerEl, mountEl, item, signal) {
    if (!containerEl || !mountEl || !item) return;

    let delayTimer = null;
    let videoEl = null;
    let gifImgEl = null;
    let stopShader = null;
    let pillEl = null;
    let barEl = null;

    const stopPreview = () => {
      clearTimeout(delayTimer);
      delayTimer = null;
      containerEl.classList.remove("is-previewing", "is-image-previewing");
      if (stopShader) { stopShader(); stopShader = null; }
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

    if (signal) signal.addEventListener("abort", stopPreview);

    const startPreview = () => {
      if (activePreviewCleanup && activePreviewCleanup !== stopPreview) activePreviewCleanup();
      activePreviewCleanup = stopPreview;

      const badgeText = item.Type === "Shader" ? "LIVE SHADER"
        : (item.Type === "Video" ? "VIDEO PREVIEW"
        : (item.Type === "Gif" ? "GIF PREVIEW" : "LIVE MOTION"));

      pillEl = document.createElement("span");
      pillEl.className = "wp-preview-pill";
      pillEl.innerHTML = `<span class="dot-live"></span><span>${badgeText}</span>`;
      mountEl.appendChild(pillEl);

      if (item.Type === "Shader") {
        stopShader = startWebGLShaderPreview(mountEl, item.ShaderPreset, () => {
          containerEl.classList.add("is-previewing");
        });
      } else if (item.Type === "Video") {
        const url = mediaPreviewUrl(item.Id);
        barEl = document.createElement("span");
        barEl.className = "wp-preview-bar";
        barEl.innerHTML = `<i></i>`;
        mountEl.appendChild(barEl);

        videoEl = document.createElement("video");
        videoEl.className = "wp-hover-video";
        videoEl.muted = true;
        videoEl.loop = true;
        videoEl.playsInline = true;
        videoEl.preload = "auto";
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
      } else if (item.Type === "Gif") {
        gifImgEl = document.createElement("img");
        gifImgEl.className = "wp-hover-video";
        gifImgEl.src = mediaPreviewUrl(item.Id);
        gifImgEl.onload = () => {
          if (gifImgEl) gifImgEl.classList.add("is-playing");
          containerEl.classList.add("is-previewing");
        };
        mountEl.appendChild(gifImgEl);
      } else {
        containerEl.classList.add("is-previewing", "is-image-previewing");
      }
    };

    const opts = signal ? { signal } : undefined;
    containerEl.addEventListener("pointerenter", () => {
      clearTimeout(delayTimer);
      delayTimer = setTimeout(startPreview, 90);
    }, opts);
    containerEl.addEventListener("pointerleave", stopPreview, opts);
  }

  // Persist Studio-only UI preferences (theme & floating motion)
  const readPref = (k, def) => { try { const v = localStorage.getItem(k); return v === null ? def : v; } catch { return def; } };
  const writePref = (k, v) => { try { localStorage.setItem(k, v); } catch {} };

  let isDark = readPref("aurawall.theme", "dark") !== "light";
  let floatPaused = readPref("aurawall.floatPaused", "false") === "true";
  let currentLang = "en";

  const I18N = {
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
      tip_freeze: "Freeze wallpaper to static image (0% GPU)",
      tip_pause: "Pause / Resume",
      tip_theme: "Toggle Dark / Light theme",
      tip_status: "Click to trim Engine RAM",
      tip_stk_freeze: "Click to freeze wallpaper to static image",
      tip_stk_cas: "Open <2K CAS Sharpen settings",
      tip_stk_ram: "Click to trim Engine RAM now",
      nav_library: "Explore",
      nav_sharpen: "Sharpen <2K",
      nav_gamemode: "Game Mode",
      nav_effects: "FX & Audio",
      nav_system: "Displays & Schedule",
      hero_eyebrow: "AURAWALL / DIRECT3D 11 ENGINE",
      hero_title: "Live desktop",
      hero_emphasis: "ultra-light & sharp?",
      hero_desc: "Freezes video into a 0% GPU static image while gaming and resumes at the exact second. Auto-sharpens <2K videos & images in real time with AMD CAS.",
      fact_ram_title: "Engine RAM",
      fact_gpu_title: "GPU State",
      fact_cas_title: "Auto-Sharpen <2K",
      fact_lib_title: "Library & Power",
      active_wall_label: "ACTIVE WALLPAPER",
      btn_tune_cas: "Tune CAS Sharpen",
      btn_upscale_2k: "✦ Upscale 2K",
      quick_ctrl_label: "QUICK CONTROLS",
      lbl_fillmode: "Fill Mode",
      opt_fill_cover: "Cover (Fill Screen)",
      opt_fill_contain: "Contain (Fit Frame)",
      opt_fill_stretch: "Stretch",
      opt_fill_center: "Center (Native 1:1)",
      lbl_speed: "Playback Speed",
      lbl_volume: "Video Volume",
      lbl_mute: "Mute",
      lbl_parallax: "Mouse 3D Parallax",
      lbl_breathing: "Breathing Zoom (Living Photo)",
      lib_eyebrow: "WALLPAPER LIBRARY",
      filter_all: "All",
      filter_fav: "Favorites",
      filter_video: "Videos",
      filter_image: "Images",
      filter_below2k: "< 2K (CAS)",
      lib_search_ph: "Filter wallpapers…",
      sharpen_h1_a: "Auto-sharpen",
      sharpen_h1_b: "below 2K",
      sharpen_sub: "Automatically detects images & videos below 2560×1440 and enables GPU AMD CAS + Catmull-Rom Bicubic at 60 FPS — crisp edges without haloing or extra disk space.",
      sh_p1_eye: "REAL-TIME GPU FILTER",
      sh_p1_h2_a: "Configure",
      sh_mode_lbl: "Auto-activation mode",
      sh_mode_auto: "Auto enable below 2K (Recommended)",
      sh_mode_always: "Always on for all images & videos",
      sh_mode_off: "Disabled",
      sh_thresh_lbl: "Resolution detection threshold",
      sh_th_2k: "Below 2K QHD (2560 × 1440)",
      sh_th_4k: "Below 4K UHD (3840 × 2160)",
      sh_th_1080: "Below Full HD (1920 × 1080)",
      sh_strength_lbl: "Sharpness (AMD FidelityFX CAS)",
      sh_clarity_lbl: "Micro-Clarity Boost",
      sh_bicubic_t: "Catmull-Rom Bicubic Upscaling",
      sh_bicubic_d: "Eliminates blur when upscaling 720p / 1080p video",
      sh_split_t: "Live Before/After Split Bar on Desktop",
      sh_split_d: "Left: Raw original · Right: CAS 2K enhanced",
      sh_splitpos_lbl: "Split divider position",
      sh_p2_eye: "VISUAL COMPARISON",
      sh_p2_h2_a: "Before &",
      sh_p2_h2_b: "After CAS",
      sh_p2_desc: "Drag the slider to compare sharpness, or permanently upscale below-2K images using the 16-Tap GPU Super-Res pipeline.",
      sh_offline_eye: "IMAGES BELOW 2K IN LIBRARY (OFFLINE 16-TAP UPSCALE)",
      gm_h1_a: "Gaming freeze",
      gm_h1_b: "0% GPU static",
      gm_sub: "Automatically snapshots the sharpened video frame to a static image and unloads Video Decoder + Direct3D 11 (~4–15 MB RAM, 0 MB VRAM). Resumes at the exact second when you leave the game.",
      gm_test_freeze: "Test Freeze Now",
      gm_p1_eye: "AUTOMATIC TRIGGERS",
      gm_p1_h2_a: "Gaming &",
      gm_p1_h2_b: "Power Saver",
      gm_en_t: "Smart Game Mode",
      gm_en_d: "Auto-detect DirectX Exclusive & Borderless Fullscreen games",
      gm_zv_t: "Zero-VRAM Freeze (Video → Static Image in Games)",
      gm_zv_d: "Frees 100% VRAM & video decoder while keeping a crisp frame",
      gm_fs_t: "Detect Fullscreen & Borderless Games",
      gm_fs_d: "DirectX Exclusive + windows covering 100% of display",
      gm_max_t: "Also Freeze on Maximized Windows",
      gm_max_d: "Maximum power & GPU savings while coding or browsing",
      gm_bat_t: "Auto-Freeze on Laptop Battery",
      gm_mute_t: "Mute Wallpaper When Other Apps Play Audio",
      gm_mute_d: "Avoids clash while watching YouTube, listening to music, or on Discord",
      gm_delay_lbl: "Resume grace delay after leaving game (anti Alt+Tab stutter)",
      gm_batfps_lbl: "FPS cap on battery",
      gm_p2_eye: "APPLICATION RULES",
      gm_p2_h2_a: "Games &",
      gm_p2_h2_b: "Whitelist",
      gm_p2_desc: "Add a process name (.exe) to force static freeze, pause, mute, or ignore.",
      gm_rule_ph: "e.g. VALORANT-Win64-Shipping",
      rule_freeze: "Static Freeze (0% GPU)",
      rule_pause: "Pause",
      rule_mute: "Mute Only",
      rule_ignore: "Ignore (Whitelist)",
      btn_add: "Add",
      fx_h1_a: "Visual FX &",
      fx_h1_b: "Audio Visualizer",
      fx_sub: "Turn any static image into a living scene: rain, snow, sakura petals, fireflies, real-time GPU color grading, and a 32-band desktop audio visualizer.",
      fx_reset: "Reset Defaults",
      fx_p1_eye: "REAL-TIME COLOR GRADING",
      fx_p1_h2_a: "Lighting &",
      fx_p1_h2_b: "Color",
      fx_bright: "Brightness",
      fx_contrast: "Contrast",
      fx_sat: "Saturation",
      fx_hue: "Hue Shift",
      fx_blur: "Soft Blur",
      fx_vignette: "Cinematic Vignette",
      fx_p2_eye: "GPU PARTICLES & WASAPI AUDIO",
      fx_p2_h2_a: "Weather &",
      fx_p2_h2_b: "Audio Bars",
      fx_part_lbl: "GPU particle overlay (works on images & videos)",
      part_none: "None",
      part_rain: "Rain Streaks",
      part_snow: "Soft Snow",
      part_embers: "Rising Embers",
      part_fireflies: "Glowing Fireflies",
      part_sakura: "Sakura Petals",
      fx_part_int: "Particle density",
      fx_audio_lbl: "Desktop Audio Visualizer (WASAPI Loopback 32-Band)",
      viz_none: "Off",
      viz_bars: "32-Band Spectrum Bars",
      viz_pulse: "Bass Edge Glow Pulse",
      viz_wave: "Neon Horizon Wave",
      fx_audio_sens: "Audio sensitivity",
      fx_clock_t: "Minimal Clock on Static Freeze Layer",
      fx_clock_d: "Keeps updating time even while video is frozen at 0% GPU",
      sys_h1_a: "Displays &",
      sys_h1_b: "Auto Schedule",
      sys_sub: "Full Windows 11 24H2/25H2 Raised Desktop support, independent multi-monitor setups, Morning / Afternoon / Evening / Night scheduling, and cool FPS caps.",
      sys_p1_eye: "MULTI-DISPLAY & SYSTEM",
      sys_p1_h2_a: "Display",
      sys_p1_h2_b: "Layout",
      sys_lang_lbl: "Interface Language",
      sys_layout_lbl: "Multi-monitor mode",
      mon_per: "Per-Monitor (Independent)",
      mon_clone: "Clone (Same Wallpaper)",
      mon_span: "Span Across Displays",
      sys_fps_lbl: "Max FPS cap (30 FPS recommended for laptops)",
      sys_start_t: "Start with Windows",
      sys_start_d: "Launches only ultra-light AuraWallEngine in background, without Studio UI",
      sys_reattach: "Re-attach Desktop",
      sys_cache: "Cache Folder",
      sys_p2_eye: "PLAYLIST & SCHEDULE",
      sys_p2_h2_a: "Automatic",
      sys_p2_h2_b: "Rotation",
      pl_en_t: "Enable automatic wallpaper rotation",
      pl_en_d: "Rotate by minute interval or Morning / Afternoon / Evening / Night",
      pl_mode_lbl: "Schedule mode",
      pl_mode_int: "Minute Interval (Playlist)",
      pl_mode_tod: "Time of Day (Dynamic)",
      pl_int_lbl: "Rotation interval (minutes)",
      pl_shuffle: "Shuffle order",
      pl_morn: "Morning (06:00 – 12:00)",
      pl_aft: "Afternoon (12:00 – 18:00)",
      pl_eve: "Evening (18:00 – 22:00)",
      pl_night: "Night (22:00 – 06:00)",
      footer_hint: "Close this window to free 100% UI RAM — Engine stays ultra-light in your System Tray",
      pal_title: "Search & Quick Commands",
      pal_ph: "Type wallpaper name, 'freeze', 'cas', 'workshop', 'theme'…",
      pal_nav: "Navigate",
      pal_run: "Run",
      pal_close: "Close"
    },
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
      tip_freeze: "Đóng băng thành ảnh tĩnh (0% GPU)",
      tip_pause: "Tạm dừng / Phát",
      tip_theme: "Chuyển chế độ Sáng / Tối",
      tip_status: "Bấm để dọn RAM Engine ngay",
      tip_stk_freeze: "Click để đóng băng video thành ảnh tĩnh",
      tip_stk_cas: "Mở cấu hình làm nét <2K CAS",
      tip_stk_ram: "Click để dọn RAM Engine ngay",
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
      btn_upscale_2k: "✦ Upscale ảnh 2K",
      quick_ctrl_label: "ĐIỀU KHIỂN NHANH",
      lbl_fillmode: "Chế độ hiển thị",
      opt_fill_cover: "Cover (Lấp đầy màn hình)",
      opt_fill_contain: "Contain (Giữ trọn khung)",
      opt_fill_stretch: "Stretch (Kéo giãn)",
      opt_fill_center: "Center (1:1 gốc)",
      lbl_speed: "Tốc độ phát",
      lbl_volume: "Âm lượng Video",
      lbl_mute: "Tắt tiếng",
      lbl_parallax: "Nghiêng theo chuột (Parallax)",
      lbl_breathing: "Zoom thở nhẹ (Living Photo)",
      lib_eyebrow: "THƯ VIỆN HÌNH NỀN",
      filter_all: "Tất cả",
      filter_fav: "Yêu thích",
      filter_video: "Video",
      filter_image: "Ảnh",
      filter_below2k: "< 2K (CAS)",
      lib_search_ph: "Lọc nhanh hình nền…",
      sharpen_h1_a: "Tự làm sắc nét",
      sharpen_h1_b: "dưới 2K",
      sharpen_sub: "Tự phát hiện ảnh & video dưới 2560×1440 rồi bật bộ lọc AMD CAS + Catmull-Rom Bicubic trực tiếp trên GPU ở 60 FPS — nét căng không viền trắng, không tốn ổ cứng.",
      sh_p1_eye: "BỘ LỌC THỜI GIAN THỰC",
      sh_p1_h2_a: "Cấu hình",
      sh_mode_lbl: "Chế độ tự động kích hoạt",
      sh_mode_auto: "Tự bật khi độ phân giải < 2K (Khuyên dùng)",
      sh_mode_always: "Luôn bật cho mọi ảnh & video",
      sh_mode_off: "Tắt làm nét",
      sh_thresh_lbl: "Ngưỡng nhận diện độ phân giải",
      sh_th_2k: "Dưới 2K QHD (2560 × 1440)",
      sh_th_4k: "Dưới 4K UHD (3840 × 2160)",
      sh_th_1080: "Dưới Full HD (1920 × 1080)",
      sh_strength_lbl: "Độ sắc nét (AMD FidelityFX CAS)",
      sh_clarity_lbl: "Tăng chi tiết vi mô (Micro-Clarity)",
      sh_bicubic_t: "Nội suy sắc cạnh Catmull-Rom Bicubic",
      sh_bicubic_d: "Loại bỏ độ nhòe khi phóng to video 720p / 1080p",
      sh_split_t: "Thanh chia so sánh trực tiếp trên Desktop",
      sh_split_d: "Trái: Hình gốc · Phải: Đã làm nét CAS 2K",
      sh_splitpos_lbl: "Vị trí đường chia so sánh",
      sh_p2_eye: "SO SÁNH TRỰC QUAN",
      sh_p2_h2_a: "Trước &",
      sh_p2_h2_b: "Sau CAS",
      sh_p2_desc: "Kéo thanh trượt để so sánh độ sắc nét, hoặc nâng cấp vĩnh viễn ảnh dưới 2K bằng GPU 16-Tap Super-Res.",
      sh_offline_eye: "ẢNH DƯỚI 2K TRONG THƯ VIỆN (OFFLINE 16-TAP UPSCALE)",
      gm_h1_a: "Vào game hóa",
      gm_h1_b: "ảnh tĩnh 0% GPU",
      gm_sub: "Tự động chụp khung hình video sắc nét làm ảnh tĩnh rồi giải phóng toàn bộ Video Decoder + Direct3D 11 (~4–15 MB RAM, 0 MB VRAM). Thoát game tự phát lại đúng giây cũ.",
      gm_test_freeze: "Thử đóng băng ngay",
      gm_p1_eye: "TỰ ĐỘNG KÍCH HOẠT",
      gm_p1_h2_a: "Game &",
      gm_p1_h2_b: "Tiết kiệm Pin",
      gm_en_t: "Bật Game Mode thông minh",
      gm_en_d: "Tự nhận diện game DirectX / Borderless Fullscreen",
      gm_zv_t: "Zero-VRAM Freeze (Video → Ảnh tĩnh khi vào game)",
      gm_zv_d: "Giải phóng 100% VRAM & Decoder, giữ khung hình sắc nét",
      gm_fs_t: "Nhận diện Fullscreen & Borderless Game",
      gm_fs_d: "DirectX Exclusive + cửa sổ phủ kín 100% màn hình",
      gm_max_t: "Đóng băng cả khi có cửa sổ Phóng to (Maximized)",
      gm_max_d: "Tiết kiệm tối đa điện & GPU khi đang code / lướt web",
      gm_bat_t: "Tự hóa Ảnh tĩnh khi rút sạc Laptop",
      gm_mute_t: "Tự tắt tiếng hình nền khi app khác phát âm thanh",
      gm_mute_d: "Không làm ồn khi xem YouTube, nghe nhạc hay gọi Discord",
      gm_delay_lbl: "Độ trễ phát lại khi thoát game (chống giật Alt+Tab)",
      gm_batfps_lbl: "Giới hạn FPS khi dùng Pin",
      gm_p2_eye: "QUY TẮC ỨNG DỤNG",
      gm_p2_h2_a: "Danh sách",
      gm_p2_h2_b: "Game & Whitelist",
      gm_p2_desc: "Thêm tên tiến trình (.exe) để ép đóng băng ảnh, tạm dừng, tắt tiếng hoặc bỏ qua.",
      gm_rule_ph: "vd: VALORANT-Win64-Shipping",
      rule_freeze: "Ảnh tĩnh (0% GPU)",
      rule_pause: "Tạm dừng",
      rule_mute: "Chỉ tắt tiếng",
      rule_ignore: "Bỏ qua (Whitelist)",
      btn_add: "Thêm",
      fx_h1_a: "Hiệu ứng &",
      fx_h1_b: "Sóng nhạc sống",
      fx_sub: "Biến mọi ảnh tĩnh thành hình nền sống: hạt mưa, tuyết, hoa anh đào, đom đóm, chỉnh màu GPU thời gian thực và sóng nhạc 32-Band nhảy theo âm thanh desktop.",
      fx_reset: "Khôi phục mặc định",
      fx_p1_eye: "CHỈNH MÀU THỜI GIAN THỰC",
      fx_p1_h2_a: "Ánh sáng &",
      fx_p1_h2_b: "Màu sắc",
      fx_bright: "Độ sáng (Brightness)",
      fx_contrast: "Tương phản (Contrast)",
      fx_sat: "Độ bão hòa (Saturation)",
      fx_hue: "Xoay tông màu (Hue Shift)",
      fx_blur: "Làm mờ nghệ thuật (Soft Blur)",
      fx_vignette: "Viền điện ảnh (Vignette)",
      fx_p2_eye: "HẠT GPU & WASAPI AUDIO",
      fx_p2_h2_a: "Thời tiết &",
      fx_p2_h2_b: "Sóng nhạc",
      fx_part_lbl: "Lớp hạt chuyển động (cho cả ảnh tĩnh lẫn video)",
      part_none: "Không dùng",
      part_rain: "Mưa rơi (Rain Streaks)",
      part_snow: "Tuyết rơi (Soft Snow)",
      part_embers: "Tàn lửa bay lên (Embers)",
      part_fireflies: "Đom đóm phát sáng (Fireflies)",
      part_sakura: "Cánh hoa anh đào (Sakura)",
      fx_part_int: "Mật độ hạt",
      fx_audio_lbl: "Sóng nhạc Desktop (WASAPI Loopback 32-Band)",
      viz_none: "Tắt sóng nhạc",
      viz_bars: "Cột Spectrum 32-Band",
      viz_pulse: "Hào quang viền đập theo Bass",
      viz_wave: "Dải sóng Neon Horizon",
      fx_audio_sens: "Độ nhạy sóng nhạc",
      fx_clock_t: "Đồng hồ tối giản trên nền Ảnh tĩnh",
      fx_clock_d: "Tự cập nhật giờ ngay cả khi video đã đóng băng 0% GPU",
      sys_h1_a: "Màn hình &",
      sys_h1_b: "Lịch tự động",
      sys_sub: "Hỗ trợ Windows 11 24H2/25H2 Raised Desktop, nhiều màn hình độc lập, đổi hình nền theo giờ Sáng / Trưa / Chiều / Đêm và giới hạn FPS mát máy.",
      sys_p1_eye: "ĐA MÀN HÌNH & HỆ THỐNG",
      sys_p1_h2_a: "Bố cục",
      sys_p1_h2_b: "Display",
      sys_lang_lbl: "Ngôn ngữ giao diện",
      sys_layout_lbl: "Chế độ đa màn hình",
      mon_per: "Riêng biệt từng màn hình (Per-Monitor)",
      mon_clone: "Nhân bản cùng hình nền (Clone)",
      mon_span: "Trải dài xuyên màn hình (Span)",
      sys_fps_lbl: "Giới hạn FPS tối đa (khuyên 30 FPS cho Laptop)",
      sys_start_t: "Khởi động cùng Windows",
      sys_start_d: "Chỉ chạy ngầm AuraWallEngine siêu nhẹ, không mở Studio",
      sys_reattach: "Gắn lại Desktop",
      sys_cache: "Thư mục Cache",
      sys_p2_eye: "PLAYLIST & KHUNG GIỜ",
      sys_p2_h2_a: "Đổi hình nền",
      sys_p2_h2_b: "tự động",
      pl_en_t: "Bật lịch tự động đổi hình nền",
      pl_en_d: "Đổi theo chu kỳ phút hoặc theo Sáng / Trưa / Chiều / Đêm",
      pl_mode_lbl: "Chế độ lập lịch",
      pl_mode_int: "Chu kỳ theo phút (Playlist)",
      pl_mode_tod: "Động theo khung giờ trong ngày",
      pl_int_lbl: "Chu kỳ đổi (phút)",
      pl_shuffle: "Phát ngẫu nhiên (Shuffle)",
      pl_morn: "Buổi sáng (06:00 – 12:00)",
      pl_aft: "Buổi trưa / chiều (12:00 – 18:00)",
      pl_eve: "Chiều tối (18:00 – 22:00)",
      pl_night: "Ban đêm (22:00 – 06:00)",
      footer_hint: "Đóng cửa sổ này để giải phóng 100% RAM UI — Engine vẫn chạy ngầm siêu nhẹ",
      pal_title: "Tìm kiếm & Lệnh nhanh",
      pal_ph: "Gõ tên hình nền, 'freeze', 'cas', 'workshop', 'theme'…",
      pal_nav: "Di chuyển",
      pal_run: "Thực thi",
      pal_close: "Đóng"
    }
  };

  const isVi = () => currentLang === "vi";
  const tr = (enText, viText) => (isVi() ? viText : enText);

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
        showToast(tr("Imported dropped wallpaper!", "Đã nhập hình nền mới bằng kéo-thả!"));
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
    $("popThemeLabel").textContent = !isVi()
      ? (dark ? "Switch to light theme" : "Switch to dark theme")
      : (dark ? "Chuyển sang giao diện Sáng" : "Chuyển sang giao diện Tối Navy");
    if (notifyHost) bridgeCall("set_window_theme", dark ? "dark" : "light");
  }

  function applyFloatPaused(paused) {
    floatPaused = paused;
    document.documentElement.dataset.floatPaused = String(paused);
    writePref("aurawall.floatPaused", String(paused));
    $("popFloatLabel").textContent = !isVi()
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
    applyI18n(state.config.Language || "en");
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
    currentLang = lang === "vi" ? "vi" : "en";
    const dict = I18N[currentLang] || I18N.en;
    document.documentElement.lang = currentLang;
    $("popLangLabel").textContent = currentLang === "en" ? "Language: English" : "Ngôn ngữ: Tiếng Việt";
    $("btnLangEn")?.setAttribute("aria-pressed", String(currentLang === "en"));
    $("btnLangVi")?.setAttribute("aria-pressed", String(currentLang === "vi"));
    if ($("selLanguage")) $("selLanguage").value = currentLang;
    applyTheme(isDark, false);
    applyFloatPaused(floatPaused);
    document.querySelectorAll("[data-i18n]").forEach((el) => {
      const k = el.getAttribute("data-i18n");
      if (dict[k]) el.textContent = dict[k];
    });
    document.querySelectorAll("[data-i18n-placeholder]").forEach((el) => {
      const k = el.getAttribute("data-i18n-placeholder");
      if (dict[k]) el.setAttribute("placeholder", dict[k]);
    });
    document.querySelectorAll("[data-i18n-title]").forEach((el) => {
      const k = el.getAttribute("data-i18n-title");
      if (dict[k]) el.setAttribute("title", dict[k]);
    });
    if (state.config) {
      $("valPlInterval").textContent = `${state.config.Playlist.IntervalMinutes} ${tr("min", "phút")}`;
      renderLibrary();
      renderBelow2KList();
      renderRules();
      renderTelemetry();
    }
    requestAnimationFrame(() => {
      const curTab = document.querySelector(`.nav-tab[data-tab="${activeTab}"]`);
      positionNavPill($("navSelectedPill"), curTab, true);
      positionFilterPill(true);
    });
  }

  function setLanguage(lang) {
    const next = lang === "vi" ? "vi" : "en";
    if (state.config) {
      state.config.Language = next;
      scheduleSaveConfig();
    }
    applyI18n(next);
    showToast(next === "vi" ? "Đã chuyển sang Tiếng Việt" : "Switched to English");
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
      ? tr("Zero-VRAM Freeze active · 0 MB VRAM", "Zero-VRAM Freeze đang bật · 0 MB VRAM")
      : tr("Click to trim RAM · Close Studio = 0 MB UI", "Click để dọn RAM · Đóng Studio = 0 MB UI");

    $("factGpuVal").textContent = t.ZeroVramActive ? "0% GPU" : (isPaused ? tr("Paused", "Tạm dừng") : `${Math.round(t.CurrentFps || 0)} FPS`);
    $("factGpuNote").textContent = t.ActiveReason
      ? t.ActiveReason
      : (t.ZeroVramActive
        ? tr("Frozen to static image · Click to resume", "Đã hóa ảnh tĩnh · Click để chạy lại")
        : tr("D3D11 DXVA · Click to freeze to static image", "D3D11 DXVA · Click để đóng băng ảnh tĩnh"));

    $("factCasVal").textContent = t.AutoSharpenActive
      ? `${Math.round((t.EffectiveSharpenStrength || 0) * 100)}% ON`
      : (state.config?.Sharpen?.Mode === "Off" ? "Off" : "Auto");
    $("factCasNote").textContent = t.NativeWidth && t.NativeHeight
      ? `${tr("Source", "Nguồn")} ${t.NativeWidth}×${t.NativeHeight}${t.IsBelow2K ? " (<2K)" : " (≥2K)"}`
      : "AMD FidelityFX CAS + Catmull-Rom";

    const libCount = state.config?.Library?.length || 0;
    $("factLibVal").textContent = String(libCount).padStart(2, "0");
    $("factLibNote").textContent = t.OnBattery
      ? tr(`Battery ${t.BatteryPercent}% · Drag & drop media here`, `Pin ${t.BatteryPercent}% · Kéo thả media vào đây`)
      : tr(`AC Power (${t.BatteryPercent}%) · Drag & drop media here`, `Sạc AC (${t.BatteryPercent}%) · Kéo thả media vào đây`);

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
      ? tr(`On Battery (${t.BatteryPercent}%)`, `Đang chạy Pin (${t.BatteryPercent}%)`)
      : tr(`Plugged in AC (${t.BatteryPercent}%)`, `Đang cắm sạc AC (${t.BatteryPercent}%)`);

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
            <button type="button" class="wp-act-btn ${it.Favorite ? "fav-on" : ""}" data-act="fav" title="${tr("Favorite", "Yêu thích")}">♥</button>
            ${it.Source !== "Builtin" ? `<button type="button" class="wp-act-btn" data-act="del" title="${tr("Remove", "Xóa")}">✕</button>` : ""}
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
    showToast(tr("Applied: ", "Đã áp dụng: ") + (title || id));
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

    // Re-wire unified hover-to-play preview (Shader 60fps WebGL / Video HTTPS / GIF / Image!) on #01 Featured card too!
    const featWrap = $("btnPreviewZoom")?.parentElement;
    if (featWrap) {
      if (featWrap._hoverAbort) featWrap._hoverAbort.abort();
      const ac = new AbortController();
      featWrap._hoverAbort = ac;
      attachHoverVideoPreview(featWrap, $("btnPreviewZoom"), it, ac.signal);
    }
  }

  function renderBelow2KList() {
    const box = $("below2kList");
    if (!state.config) return;
    const imgs = (state.config.Library || []).filter((x) => x.Type === "Image" && isItemBelow2K(x));
    if (imgs.length === 0) {
      box.innerHTML = `<div class="muted">${tr("No static images below 2K yet. Import a 720p/1080p image to upscale to 2K/4K here (videos below 2K are sharpened automatically in real time on the GPU!).", "Chưa có ảnh tĩnh dưới 2K. Thêm ảnh 720p/1080p để nâng cấp 2K/4K tại đây (Video dưới 2K được làm nét tự động trên GPU thời gian thực!).")}</div>`;
      return;
    }
    box.innerHTML = "";
    imgs.forEach((it) => {
      const row = document.createElement("div");
      row.className = "list-row";
      row.innerHTML = `
        <div><strong>${escapeHtml(it.Title)}</strong><small>${it.NativeWidth}×${it.NativeHeight}${it.Upscaled2KPath ? tr(" · 2K/4K upscaled", " · Đã có bản 2K/4K") : ""}</small></div>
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
    showToast(tr(`Upscaling with 16-Tap GPU + CAS to ${tier.toUpperCase()}…`, `Đang nâng cấp GPU 16-Tap + CAS lên ${tier.toUpperCase()}…`));
    const r = await bridgeCall("upscale_image", { id, tier });
    if (r.ok && r.data) {
      const parsed = JSON.parse(r.data);
      state.config.Library = parsed.library;
      renderLibrary(); renderInspector(); renderBelow2KList();
      showToast(tr(`Upscaled to crisp ${tier.toUpperCase()} successfully!`, `Đã nâng cấp ${tier.toUpperCase()} sắc nét thành công!`));
    } else {
      showToast(tr("Upscale error: ", "Lỗi nâng cấp: ") + (r.error || "Unknown"));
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
          <button type="button" class="wp-act-btn" title="${tr("Remove", "Xóa")}">✕</button>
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
        showToast(tr(`Assigned to ${m.FriendlyName}`, `Đã gán cho ${m.FriendlyName}`));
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
    if ($("selLanguage")) $("selLanguage").value = c.Language === "vi" ? "vi" : "en";
    $("rngTargetFps").value = c.TargetFps; $("valTargetFps").textContent = c.TargetFps + " FPS";
    $("chkStartup").checked = !!c.StartWithWindows;
    $("chkPlEnabled").checked = !!c.Playlist.Enabled;
    $("selPlMode").value = c.Playlist.Mode || "Interval";
    $("rngPlInterval").value = c.Playlist.IntervalMinutes; $("valPlInterval").textContent = `${c.Playlist.IntervalMinutes} ${tr("min", "phút")}`;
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
      { title: tr("Freeze to Static Image (0% GPU)", "Đóng băng thành Ảnh tĩnh (0% GPU)"), desc: tr("Toggle Zero-VRAM Game Mode Freeze immediately", "Bật / tắt Zero-VRAM Game Mode Freeze ngay"), type: "Action", keys: "freeze game mode anh tinh gpu", run: () => toggleFreeze() },
      { title: tr("Import Video / Image to Library", "Thêm Video / Ảnh vào thư viện"), desc: tr("Open file picker to add local wallpapers", "Mở hộp thoại chọn file media từ máy"), type: "Action", keys: "import them video anh media", run: () => triggerImport() },
      { title: tr("Scan Steam Wallpaper Engine Workshop", "Quét Steam Wallpaper Engine Workshop"), desc: tr("Auto-discover and import Steam Workshop 431960 items", "Tự tìm & nhập hình nền từ thư mục Steam 431960"), type: "Action", keys: "steam workshop scan quet", run: () => triggerWorkshop() },
      { title: tr("Open Auto-Sharpen <2K (AMD CAS)", "Mở cấu hình Làm nét <2K (AMD CAS)"), desc: tr("Tune CAS strength, Bicubic upscaling & Desktop Split Compare", "Chỉnh độ sắc nét, Bicubic và thanh so sánh Desktop"), type: "Tab", keys: "cas sharpen lam net 2k upscale", run: () => switchTab("sharpen") },
      { title: tr("Open Game Mode & App Rules", "Mở Game Mode & Quy tắc ứng dụng"), desc: tr("Manage game list, laptop battery freeze, and whitelist", "Quản lý danh sách game, pin laptop, whitelist"), type: "Tab", keys: "game mode pin battery rules", run: () => switchTab("gamemode") },
      { title: tr("Open Visual FX & WASAPI Audio Visualizer", "Mở Hiệu ứng hạt & Sóng nhạc WASAPI"), desc: tr("Rain, snow, sakura petals, color grading & 32-band audio bars", "Mưa, tuyết, hoa anh đào, sóng nhạc 32-Band"), type: "Tab", keys: "effect hieu ung audio mua tuyet sakura", run: () => switchTab("effects") },
      { title: tr("Toggle Dark / Light Theme", "Đổi giao diện Sáng / Tối Navy"), desc: tr("Switch between Navy Dark & Editorial Light", "Chuyển đổi giữa Navy Dark & Editorial Light"), type: "Theme", keys: "theme sang toi dark light", run: () => { applyTheme(!isDark); showToast(isDark ? tr("Switched to Navy Dark", "Đã chuyển Navy Dark") : tr("Switched to Editorial Light", "Đã chuyển Editorial Light")); } },
      { title: tr("Switch Language (English / Tiếng Việt)", "Đổi ngôn ngữ (Tiếng Việt / English)"), desc: tr("Toggle interface language between English and Vietnamese", "Chuyển đổi giao diện giữa Tiếng Anh và Tiếng Việt"), type: "Action", keys: "language ngon ngu english vietnamese en vi", run: () => setLanguage(isVi() ? "en" : "vi") },
      { title: tr("Trim Engine RAM Now", "Dọn RAM Engine ngay"), desc: tr("Release unused working-set memory", "Giải phóng bộ nhớ đệm không dùng"), type: "Action", keys: "ram trim memory don ram", run: () => triggerTrimRam() }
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
      list.innerHTML = `<div class="muted" style="padding:14px 6px;">${tr("No matching results found.", "Không tìm thấy kết quả phù hợp.")}</div>`;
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
    const r = await bridgeCall("pick_files", currentLang);
    if (r.ok && r.data && !r.data.includes("cancelled")) {
      await loadFullState();
      showToast(tr("Added media to wallpaper library!", "Đã thêm hình nền vào thư viện!"));
    }
  }
  async function triggerWorkshop() {
    showToast(tr("Scanning Steam Wallpaper Engine Workshop…", "Đang quét Steam Wallpaper Engine Workshop…"));
    const r = await bridgeCall("scan_workshop");
    if (r.ok && r.data) {
      const d = JSON.parse(r.data);
      state.config.Library = d.library;
      renderLibrary(); renderBelow2KList();
      showToast(d.importedCount > 0
        ? tr(`Imported ${d.importedCount} Workshop wallpaper(s)!`, `Đã nhập ${d.importedCount} hình nền Workshop!`)
        : tr("No new Workshop items found.", "Không tìm thấy mục Workshop mới."));
    }
  }
  async function toggleFreeze() {
    const r = await bridgeCall("toggle_manual_freeze");
    if (r.ok && r.data) { state.telemetry = JSON.parse(r.data); renderTelemetry(); }
  }
  async function triggerTrimRam() {
    const r = await bridgeCall("trim_memory");
    if (r.ok && r.data) {
      state.telemetry = JSON.parse(r.data);
      renderTelemetry();
      showToast(tr("Engine RAM trimmed!", "Đã tối ưu bộ nhớ RAM Engine!"));
    }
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
    $("popReattach").addEventListener("click", async () => { closePopover(); await bridgeCall("reattach_desktop"); showToast(tr("Desktop layer re-attached!", "Đã gắn lại lớp Desktop!")); });
    $("popTrimRam").addEventListener("click", () => { closePopover(); triggerTrimRam(); });
    $("popOpenData").addEventListener("click", () => { closePopover(); bridgeCall("open_cache_folder"); });
    $("popTheme").addEventListener("click", () => { closePopover(); applyTheme(!isDark); });
    $("popFloatToggle").addEventListener("click", () => { closePopover(); applyFloatPaused(!floatPaused); });
    $("popLang").addEventListener("click", () => {
      closePopover();
      setLanguage(isVi() ? "en" : "vi");
    });
    $("btnLangEn")?.addEventListener("click", () => setLanguage("en"));
    $("btnLangVi")?.addEventListener("click", () => setLanguage("vi"));
    $("selLanguage")?.addEventListener("change", (e) => setLanguage(e.target.value));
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
      showToast(tr("Visual effects reset to defaults.", "Đã khôi phục hiệu ứng mặc định."));
    });

    // System & Playlist
    bindSel("selMonitorLayout", (v) => state.config.MonitorLayout = v);
    bindRange("rngTargetFps", (v) => state.config.TargetFps = Math.round(v), "valTargetFps", (v) => Math.round(v) + " FPS");
    bindCheck("chkStartup", (v) => state.config.StartWithWindows = v);
    bindCheck("chkPlEnabled", (v) => state.config.Playlist.Enabled = v);
    $("selPlMode").addEventListener("change", (e) => { state.config.Playlist.Mode = e.target.value; togglePlBoxes(); scheduleSaveConfig(); });
    bindRange("rngPlInterval", (v) => state.config.Playlist.IntervalMinutes = Math.round(v), "valPlInterval", (v) => `${Math.round(v)} ${tr("min", "phút")}`);
    bindCheck("chkPlShuffle", (v) => state.config.Playlist.Shuffle = v);
    bindSel("selMorning", (v) => state.config.Playlist.MorningId = v);
    bindSel("selAfternoon", (v) => state.config.Playlist.AfternoonId = v);
    bindSel("selEvening", (v) => state.config.Playlist.EveningId = v);
    bindSel("selNight", (v) => state.config.Playlist.NightId = v);

    $("btnReattach").addEventListener("click", async () => { await bridgeCall("reattach_desktop"); showToast(tr("Desktop layer re-attached!", "Đã gắn lại lớp Desktop!")); });
    $("btnOpenData").addEventListener("click", () => bridgeCall("open_cache_folder"));
    $("btnQuitAll").addEventListener("click", () => bridgeCall("quit_all"));

    wireStickerParallax();
  }

  applyI18n("en");
  applyTheme(isDark, true);
  applyFloatPaused(floatPaused);
  wireEvents();
  loadFullState();
  setInterval(pollTelemetry, 1200);
})();
