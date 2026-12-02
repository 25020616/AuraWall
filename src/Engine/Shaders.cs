namespace AuraWall.Engine
{
    internal static class Shaders
    {
        // Fullscreen triangle vertex shader (3 vertices, zero vertex buffers needed)
        public const string FullscreenVS = @"
struct VSOut {
    float4 pos : SV_POSITION;
    float2 uv  : TEXCOORD0;
};

VSOut VSMain(uint id : SV_VertexID) {
    VSOut o;
    float2 uv = float2((id << 1) & 2, id & 2);
    o.uv = uv;
    o.pos = float4(uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
    return o;
}
";

        // Master Media + AMD FidelityFX CAS Auto-Sharpen (<2K) + Catmull-Rom Bicubic + Color Grading + Particles + Audio Viz
        public const string MediaEnhancerPS = @"
Texture2D SourceTex : register(t0);
SamplerState LinearClamp : register(s0);

cbuffer RenderParams : register(b0) {
    float2 OutputSize;
    float2 SourceSize;
    float  Time;
    float  SharpenStrength;   // 0..1 AMD FidelityFX CAS
    float  BicubicEnabled;    // 0 or 1
    float  ClarityBoost;      // 0..0.4
    float  Brightness;
    float  Contrast;
    float  Saturation;
    float  HueRadians;
    float  BlurAmount;        // 0..1
    float  VignetteAmount;    // 0..1
    float  FadeAlpha;         // 0..1 smooth resume fade
    float  FillMode;          // 0=Cover, 1=Contain, 2=Stretch, 3=Center
    float2 MouseNorm;         // -1..1
    float  ParallaxStrength;  // 0..1
    float  BreathingEnabled;  // 0 or 1
    float  ParticleType;      // 0=None, 1=Rain, 2=Snow, 3=Embers, 4=Fireflies, 5=Sakura
    float  ParticleIntensity; // 0..1
    float  AudioVizMode;      // 0=None, 1=Bars, 2=Pulse, 3=Wave
    float  AudioEnergy;       // 0..2 overall bass/energy
    float  SplitCompare;      // 0 or 1
    float  SplitPos;          // 0..1
    float  ShaderPresetId;    // used in procedural shader
    float  Padding0;
    float4 AudioBands[8];     // 32 frequency bands packed into 8 float4
};

float getBand(int idx) {
    idx = clamp(idx, 0, 31);
    float4 v = AudioBands[idx >> 2];
    int c = idx & 3;
    if (c == 0) return v.x;
    if (c == 1) return v.y;
    if (c == 2) return v.z;
    return v.w;
}

float hash21(float2 p) {
    p = frac(p * float2(234.34, 435.345));
    p += dot(p, p + 34.23);
    return frac(p.x * p.y);
}

// Fast 5-tap Jimenez / Filmic Catmull-Rom Bicubic upscaling (crisp edges, eliminates bilinear blur)
float3 SampleCatmullRom(float2 uv, float2 texSize) {
    float2 samplePos = uv * texSize;
    float2 texPos1 = floor(samplePos - 0.5) + 0.5;
    float2 f = samplePos - texPos1;
    float2 w0 = f * (-0.5 + f * (1.0 - 0.5 * f));
    float2 w1 = 1.0 + f * f * (-2.5 + 1.5 * f);
    float2 w2 = f * (0.5 + f * (2.0 - 1.5 * f));
    float2 w3 = f * f * (-0.5 + 0.5 * f);

    float2 w12 = w1 + w2;
    float2 offset12 = w2 / max(w12, 0.0001);

    float2 texPos0 = (texPos1 - 1.0) / texSize;
    float2 texPos3 = (texPos1 + 2.0) / texSize;
    float2 texPos12 = (texPos1 + offset12) / texSize;

    float3 result = 0.0;
    result += SourceTex.SampleLevel(LinearClamp, float2(texPos12.x, texPos0.y), 0).rgb * (w12.x * w0.y);
    result += SourceTex.SampleLevel(LinearClamp, float2(texPos0.x, texPos12.y), 0).rgb * (w0.x * w12.y);
    result += SourceTex.SampleLevel(LinearClamp, float2(texPos12.x, texPos12.y), 0).rgb * (w12.x * w12.y);
    result += SourceTex.SampleLevel(LinearClamp, float2(texPos3.x, texPos12.y), 0).rgb * (w3.x * w12.y);
    result += SourceTex.SampleLevel(LinearClamp, float2(texPos12.x, texPos3.y), 0).rgb * (w12.x * w3.y);

    float totalW = (w12.x * w0.y) + (w0.x * w12.y) + (w12.x * w12.y) + (w3.x * w12.y) + (w12.x * w3.y);
    return saturate(result / max(totalW, 0.0001));
}

float luma(float3 c) {
    return dot(c, float3(0.299, 0.587, 0.114));
}

// Real AMD FidelityFX Contrast Adaptive Sharpening (CAS) with anti-ringing + local clarity
float3 ApplyCAS(float2 uv, float2 texSize, float strength, float clarity) {
    float2 px = 1.0 / max(texSize, float2(1.0, 1.0));
    // Sample base with Catmull-Rom when upscaling <2K media, else crisp linear
    float3 e = (BicubicEnabled > 0.5) ? SampleCatmullRom(uv, texSize) : SourceTex.SampleLevel(LinearClamp, uv, 0).rgb;

    float3 b = SourceTex.SampleLevel(LinearClamp, uv + float2(0.0, -px.y), 0).rgb;
    float3 d = SourceTex.SampleLevel(LinearClamp, uv + float2(-px.x, 0.0), 0).rgb;
    float3 f = SourceTex.SampleLevel(LinearClamp, uv + float2(px.x, 0.0), 0).rgb;
    float3 h = SourceTex.SampleLevel(LinearClamp, uv + float2(0.0, px.y), 0).rgb;

    float3 a = SourceTex.SampleLevel(LinearClamp, uv + float2(-px.x, -px.y), 0).rgb;
    float3 c = SourceTex.SampleLevel(LinearClamp, uv + float2(px.x, -px.y), 0).rgb;
    float3 g = SourceTex.SampleLevel(LinearClamp, uv + float2(-px.x, px.y), 0).rgb;
    float3 i = SourceTex.SampleLevel(LinearClamp, uv + float2(px.x, px.y), 0).rgb;

    // Soft min/max across 3x3 cross + corners (AMD CAS reference formulation)
    float3 mnRGB = min(min(min(d, e), min(f, b)), h);
    float3 mnRGB2 = min(mnRGB, min(min(a, c), min(g, i)));
    mnRGB += mnRGB2;

    float3 mxRGB = max(max(max(d, e), max(f, b)), h);
    float3 mxRGB2 = max(mxRGB, max(max(a, c), max(g, i)));
    mxRGB += mxRGB2;

    // Contrast-adaptive amplification (sharpens low-contrast soft textures without haloing hard edges!)
    float3 rcpMRGB = rcp(max(mxRGB, 0.0001));
    float3 ampRGB = saturate(min(mnRGB, 2.0 - mxRGB) * rcpMRGB);
    ampRGB = sqrt(ampRGB);

    float peak = -rcp(lerp(8.0, 5.0, saturate(strength)));
    float3 wRGB = ampRGB * peak;
    float3 rcpWeight = rcp(1.0 + 4.0 * wRGB);

    float3 sharp = saturate(((b + d + f + h) * wRGB + e) * rcpWeight);

    // Subtle multi-radius local micro-clarity (makes 720p/1080p textures pop like native 2K)
    if (clarity > 0.001) {
        float2 widePx = px * 2.25;
        float3 avgWide = 0.25 * (
            SourceTex.SampleLevel(LinearClamp, uv + float2(-widePx.x, -widePx.y), 0).rgb +
            SourceTex.SampleLevel(LinearClamp, uv + float2( widePx.x, -widePx.y), 0).rgb +
            SourceTex.SampleLevel(LinearClamp, uv + float2(-widePx.x,  widePx.y), 0).rgb +
            SourceTex.SampleLevel(LinearClamp, uv + float2( widePx.x,  widePx.y), 0).rgb
        );
        float3 detail = sharp - avgWide;
        // Soft clamp detail to avoid overshoot
        detail = clamp(detail, -0.18, 0.18);
        sharp = saturate(sharp + detail * clarity);
    }

    // Final anti-ringing guard
    float3 localMin = min(min(min(d, e), min(f, b)), h) * 0.92;
    float3 localMax = max(max(max(d, e), max(f, b)), h) * 1.08;
    return saturate(clamp(sharp, localMin, localMax));
}

float3 RotateHue(float3 col, float angle) {
    if (abs(angle) < 0.001) return col;
    float3 k = float3(0.57735, 0.57735, 0.57735);
    float cosA = cos(angle);
    return col * cosA + cross(k, col) * sin(angle) + k * dot(k, col) * (1.0 - cosA);
}

float3 ApplyParticles(float3 col, float2 uv, float aspect) {
    int pType = (int)(ParticleType + 0.5);
    if (pType <= 0 || ParticleIntensity <= 0.01) return col;

    float2 pUv = float2(uv.x * aspect, uv.y);
    float intens = ParticleIntensity;

    if (pType == 1) { // Rain
        float acc = 0.0;
        [unroll]
        for (int layer = 0; layer < 3; layer++) {
            float fl = (float)layer;
            float scale = 18.0 + fl * 12.0;
            float2 st = pUv;
            st.x += st.y * 0.14;
            st.y -= Time * (2.6 + fl * 0.9);
            float2 grid = st * float2(scale, scale * 0.18);
            float2 id = floor(grid);
            float2 f = frac(grid);
            float rnd = hash21(id + fl * 19.3);
            if (rnd > 0.72 - intens * 0.25) {
                float xOff = 0.15 + 0.7 * frac(rnd * 37.1);
                float dx = abs(f.x - xOff) * 18.0;
                float streak = smoothstep(1.0, 0.0, dx) * smoothstep(0.0, 0.4, f.y) * smoothstep(1.0, 0.75, f.y);
                acc += streak * (0.28 + 0.18 * (2.0 - fl));
            }
        }
        col = saturate(col + float3(0.72, 0.84, 1.0) * acc * intens);
    }
    else if (pType == 2) { // Snow
        float acc = 0.0;
        [unroll]
        for (int layer = 0; layer < 3; layer++) {
            float fl = (float)layer;
            float scale = 8.0 + fl * 6.0;
            float2 st = pUv * scale;
            st.y -= Time * (0.65 + fl * 0.35);
            st.x += sin(Time * (0.6 + fl * 0.2) + st.y * 0.4) * 0.45;
            float2 id = floor(st);
            float2 f = frac(st) - 0.5;
            float rnd = hash21(id + fl * 41.7);
            if (rnd > 0.55 - intens * 0.25) {
                float2 off = float2(frac(rnd * 17.3) - 0.5, frac(rnd * 91.1) - 0.5) * 0.55;
                float r = 0.06 + 0.09 * frac(rnd * 13.7);
                float d = length(f - off);
                acc += smoothstep(r, r * 0.15, d) * (0.55 - fl * 0.12);
            }
        }
        col = saturate(col + float3(0.95, 0.98, 1.0) * acc * intens);
    }
    else if (pType == 3) { // Embers
        float3 glow = 0.0;
        [unroll]
        for (int layer = 0; layer < 3; layer++) {
            float fl = (float)layer;
            float scale = 7.0 + fl * 5.0;
            float2 st = pUv * scale;
            st.y += Time * (0.85 + fl * 0.45);
            st.x += sin(Time * 1.3 + st.y * 0.8 + fl) * 0.5;
            float2 id = floor(st);
            float2 f = frac(st) - 0.5;
            float rnd = hash21(id + fl * 29.1);
            if (rnd > 0.65 - intens * 0.25) {
                float2 off = float2(frac(rnd * 19.3) - 0.5, frac(rnd * 53.1) - 0.5) * 0.6;
                float flicker = 0.55 + 0.45 * sin(Time * 7.0 + rnd * 40.0);
                float d = length(f - off);
                float core = smoothstep(0.11, 0.01, d) * flicker;
                float halo = exp(-d * 14.0) * 0.5 * flicker;
                float fadeTop = smoothstep(0.0, 0.75, uv.y);
                glow += (float3(1.0, 0.45, 0.12) * halo + float3(1.0, 0.85, 0.35) * core) * fadeTop;
            }
        }
        col = saturate(col + glow * intens);
    }
    else if (pType == 4) { // Fireflies
        float3 glow = 0.0;
        [unroll]
        for (int layer = 0; layer < 2; layer++) {
            float fl = (float)layer;
            float scale = 5.5 + fl * 4.0;
            float2 st = pUv * scale;
            float2 id = floor(st);
            float2 f = frac(st) - 0.5;
            float rnd = hash21(id + fl * 73.1);
            if (rnd > 0.55 - intens * 0.25) {
                float2 off = float2(sin(Time * (0.7 + rnd) + rnd * 15.0), cos(Time * (0.6 + rnd * 0.5) + rnd * 23.0)) * 0.32;
                float pulse = 0.25 + 0.75 * pow(0.5 + 0.5 * sin(Time * 2.2 + rnd * 30.0), 2.0);
                float d = length(f - off);
                float orb = exp(-d * 18.0) * pulse;
                glow += lerp(float3(0.45, 1.0, 0.65), float3(0.95, 1.0, 0.45), frac(rnd * 9.3)) * orb;
            }
        }
        col = saturate(col + glow * intens * 0.85);
    }
    else if (pType == 5) { // Sakura petals
        float3 petals = 0.0;
        [unroll]
        for (int layer = 0; layer < 3; layer++) {
            float fl = (float)layer;
            float scale = 6.0 + fl * 4.5;
            float2 st = pUv * scale;
            st.y -= Time * (0.55 + fl * 0.25);
            st.x -= Time * (0.35 + fl * 0.15) + sin(Time * 1.1 + st.y * 0.6) * 0.5;
            float2 id = floor(st);
            float2 f = frac(st) - 0.5;
            float rnd = hash21(id + fl * 61.3);
            if (rnd > 0.64 - intens * 0.24) {
                float2 off = float2(frac(rnd * 11.7) - 0.5, frac(rnd * 31.3) - 0.5) * 0.5;
                float2 q = f - off;
                float ang = Time * (1.2 + rnd * 2.0) + rnd * 6.28;
                float ca = cos(ang), sa = sin(ang);
                q = float2(q.x * ca - q.y * sa, q.x * sa + q.y * ca);
                q.y *= 1.9;
                float d = length(q);
                float mask = smoothstep(0.11, 0.04, d);
                petals += lerp(float3(1.0, 0.72, 0.84), float3(1.0, 0.90, 0.95), frac(rnd * 5.7)) * mask * 0.75;
            }
        }
        col = saturate(col + petals * intens);
    }

    return col;
}

float3 ApplyAudioVisualizer(float3 col, float2 uv) {
    int mode = (int)(AudioVizMode + 0.5);
    if (mode <= 0) return col;

    if (mode == 1) { // Sleek translucent spectrum bars along bottom
        float barAreaX = (uv.x - 0.12) / 0.76;
        if (barAreaX >= 0.0 && barAreaX <= 1.0 && uv.y > 0.72) {
            float fIdx = barAreaX * 32.0;
            int idx = clamp((int)floor(fIdx), 0, 31);
            float cellX = frac(fIdx);
            float val = saturate(getBand(idx));
            float barH = 0.01 + val * 0.21;
            float fromBottom = 0.95 - uv.y;
            if (fromBottom >= 0.0 && fromBottom <= barH && cellX > 0.18 && cellX < 0.82) {
                float grad = fromBottom / max(barH, 0.001);
                float3 barCol = lerp(float3(0.18, 0.82, 1.0), float3(0.76, 0.42, 1.0), grad);
                float cap = smoothstep(barH - 0.012, barH, fromBottom);
                barCol = lerp(barCol, float3(1.0, 1.0, 1.0), cap * 0.55);
                col = lerp(col, barCol, 0.78);
            }
            // Soft mirror reflection glow
            if (uv.y > 0.95 && uv.y < 0.985 && cellX > 0.18 && cellX < 0.82) {
                float refl = 1.0 - (uv.y - 0.95) / 0.035;
                col += float3(0.25, 0.72, 1.0) * val * refl * 0.25;
            }
        }
    }
    else if (mode == 2) { // Ambient bass pulse edge aura
        float2 edge = abs(uv - 0.5) * 2.0;
        float rim = pow(saturate(max(edge.x, edge.y)), 4.0);
        float3 aura = lerp(float3(0.16, 0.68, 1.0), float3(0.88, 0.28, 0.95), 0.5 + 0.5 * sin(Time * 0.8 + uv.x * 3.0));
        col = saturate(col + aura * rim * saturate(AudioEnergy) * 0.45);
    }
    else if (mode == 3) { // Neon waveform ribbon
        float fIdx = uv.x * 31.0;
        int i0 = clamp((int)floor(fIdx), 0, 31);
        int i1 = min(i0 + 1, 31);
        float v = lerp(getBand(i0), getBand(i1), frac(fIdx));
        float targetY = 0.88 - v * 0.14 - 0.015 * sin(uv.x * 16.0 + Time * 3.0) * saturate(AudioEnergy + 0.15);
        float d = abs(uv.y - targetY);
        float lineCore = exp(-d * 240.0);
        float lineGlow = exp(-d * 38.0) * 0.45;
        float3 neon = lerp(float3(0.15, 0.92, 1.0), float3(0.95, 0.35, 0.85), uv.x);
        col = saturate(col + neon * (lineCore + lineGlow));
    }
    return col;
}

float4 PSMain(float4 pos : SV_POSITION, float2 uv : TEXCOORD0) : SV_TARGET {
    float outAspect = OutputSize.x / max(OutputSize.y, 1.0);
    float srcAspect = SourceSize.x / max(SourceSize.y, 1.0);

    // Subtle audio beat zoom in Pulse mode + Breathing motion + Mouse parallax
    float zoom = 1.0;
    if (BreathingEnabled > 0.5) {
        zoom += 0.025 + 0.025 * sin(Time * 0.42);
    }
    if (ParallaxStrength > 0.005) {
        zoom += ParallaxStrength * 0.06;
    }
    if ((int)(AudioVizMode + 0.5) == 2) {
        zoom += saturate(AudioEnergy) * 0.018;
    }

    float2 sampleUv = (uv - 0.5) / zoom + 0.5;
    if (ParallaxStrength > 0.005) {
        sampleUv -= MouseNorm * (ParallaxStrength * 0.025);
    }

    // Aspect FillMode: 0=Cover, 1=Contain, 2=Stretch, 3=Center
    int fill = (int)(FillMode + 0.5);
    bool outside = false;
    if (fill == 0) { // Cover
        if (outAspect > srcAspect) {
            float scale = srcAspect / outAspect;
            sampleUv.y = (sampleUv.y - 0.5) * scale + 0.5;
        } else {
            float scale = outAspect / srcAspect;
            sampleUv.x = (sampleUv.x - 0.5) * scale + 0.5;
        }
    } else if (fill == 1) { // Contain
        if (outAspect > srcAspect) {
            float scale = outAspect / srcAspect;
            sampleUv.x = (sampleUv.x - 0.5) * scale + 0.5;
        } else {
            float scale = srcAspect / outAspect;
            sampleUv.y = (sampleUv.y - 0.5) * scale + 0.5;
        }
        if (sampleUv.x < 0.0 || sampleUv.x > 1.0 || sampleUv.y < 0.0 || sampleUv.y > 1.0) outside = true;
    } else if (fill == 3) { // Center (1:1 pixels)
        float2 ratio = OutputSize / max(SourceSize, float2(1.0, 1.0));
        sampleUv = (sampleUv - 0.5) * ratio + 0.5;
        if (sampleUv.x < 0.0 || sampleUv.x > 1.0 || sampleUv.y < 0.0 || sampleUv.y > 1.0) outside = true;
    }

    float3 col = float3(0.03, 0.035, 0.05);
    if (!outside) {
        bool useEnhance = (SharpenStrength > 0.005 || BicubicEnabled > 0.5);
        if (SplitCompare > 0.5 && uv.x < SplitPos) {
            // Left half: Raw standard bilinear for live Before/After comparison
            col = SourceTex.SampleLevel(LinearClamp, sampleUv, 0).rgb;
        } else if (useEnhance) {
            col = ApplyCAS(sampleUv, SourceSize, SharpenStrength, ClarityBoost);
        } else {
            col = SourceTex.SampleLevel(LinearClamp, sampleUv, 0).rgb;
        }

        // Optional smooth 9-tap blur
        if (BlurAmount > 0.005) {
            float2 stepPx = (1.0 / max(OutputSize, float2(1.0, 1.0))) * (BlurAmount * 14.0);
            float3 blurCol = col * 0.20;
            blurCol += SourceTex.SampleLevel(LinearClamp, sampleUv + float2(-stepPx.x, 0), 0).rgb * 0.12;
            blurCol += SourceTex.SampleLevel(LinearClamp, sampleUv + float2( stepPx.x, 0), 0).rgb * 0.12;
            blurCol += SourceTex.SampleLevel(LinearClamp, sampleUv + float2(0, -stepPx.y), 0).rgb * 0.12;
            blurCol += SourceTex.SampleLevel(LinearClamp, sampleUv + float2(0,  stepPx.y), 0).rgb * 0.12;
            blurCol += SourceTex.SampleLevel(LinearClamp, sampleUv + float2(-stepPx.x, -stepPx.y), 0).rgb * 0.08;
            blurCol += SourceTex.SampleLevel(LinearClamp, sampleUv + float2( stepPx.x, -stepPx.y), 0).rgb * 0.08;
            blurCol += SourceTex.SampleLevel(LinearClamp, sampleUv + float2(-stepPx.x,  stepPx.y), 0).rgb * 0.08;
            blurCol += SourceTex.SampleLevel(LinearClamp, sampleUv + float2( stepPx.x,  stepPx.y), 0).rgb * 0.08;
            col = lerp(col, blurCol, saturate(BlurAmount));
        }
    }

    // Color grading
    col = (col - 0.5) * Contrast + 0.5;
    col *= Brightness;
    float lum = luma(col);
    col = lerp(float3(lum, lum, lum), col, Saturation);
    col = RotateHue(col, HueRadians);
    col = saturate(col);

    // Vignette
    if (VignetteAmount > 0.001) {
        float2 d = uv - 0.5;
        float vig = 1.0 - dot(d, d) * (1.8 * VignetteAmount);
        col *= saturate(vig);
    }

    // Particles & Audio Visualizer
    col = ApplyParticles(col, uv, outAspect);
    col = ApplyAudioVisualizer(col, uv);

    // Glowing divider line for Desktop Split Compare
    if (SplitCompare > 0.5) {
        float lineDist = abs(uv.x - SplitPos) * OutputSize.x;
        if (lineDist < 2.0) {
            col = lerp(col, float3(0.35, 0.90, 1.0), 0.95);
        }
    }

    col *= saturate(FadeAlpha);
    return float4(col, 1.0);
}
";

        // High-Quality Offline 2K/4K Super-Resolution Upscaler (16-tap Catmull-Rom + Edge-Directed CAS)
        public const string OfflineUpscalePS = @"
Texture2D SourceTex : register(t0);
SamplerState LinearClamp : register(s0);

cbuffer UpscaleParams : register(b0) {
    float2 OutputSize;
    float2 SourceSize;
    float  SharpenStrength;
    float  ClarityBoost;
    float2 Padding;
};

float4 cubicWeights(float x) {
    float x2 = x * x;
    float x3 = x2 * x;
    float w0 = (-x3 + 2.0 * x2 - x) * 0.5;
    float w1 = (3.0 * x3 - 5.0 * x2 + 2.0) * 0.5;
    float w2 = (-3.0 * x3 + 4.0 * x2 + x) * 0.5;
    float w3 = (x3 - x2) * 0.5;
    return float4(w0, w1, w2, w3);
}

float3 SampleBicubic16(float2 uv, float2 texSize) {
    float2 pos = uv * texSize - 0.5;
    float2 f = frac(pos);
    float2 basePos = floor(pos) + 0.5;
    float4 wx = cubicWeights(f.x);
    float4 wy = cubicWeights(f.y);
    float2 inv = 1.0 / texSize;

    float3 sum = 0.0;
    float wArrX[4] = { wx.x, wx.y, wx.z, wx.w };
    float wArrY[4] = { wy.x, wy.y, wy.z, wy.w };

    [unroll]
    for (int j = -1; j <= 2; j++) {
        float3 row = 0.0;
        [unroll]
        for (int i = -1; i <= 2; i++) {
            float2 p = (basePos + float2((float)i, (float)j)) * inv;
            row += SourceTex.SampleLevel(LinearClamp, p, 0).rgb * wArrX[i + 1];
        }
        sum += row * wArrY[j + 1];
    }
    return saturate(sum);
}

float4 PSMain(float4 pos : SV_POSITION, float2 uv : TEXCOORD0) : SV_TARGET {
    float2 px = 1.0 / max(SourceSize, float2(1.0, 1.0));
    float2 outPx = 1.0 / max(OutputSize, float2(1.0, 1.0));

    float3 e = SampleBicubic16(uv, SourceSize);
    float3 b = SampleBicubic16(uv + float2(0.0, -outPx.y), SourceSize);
    float3 d = SampleBicubic16(uv + float2(-outPx.x, 0.0), SourceSize);
    float3 f = SampleBicubic16(uv + float2( outPx.x, 0.0), SourceSize);
    float3 h = SampleBicubic16(uv + float2(0.0,  outPx.y), SourceSize);

    // Multi-scale CAS using output-resolution neighbors + source-resolution structure
    float3 mn = min(min(min(d, e), min(f, b)), h);
    float3 mx = max(max(max(d, e), max(f, b)), h);
    float3 amp = sqrt(saturate(min(mn, 1.0 - mx) / max(mx, 0.0001)));
    float peak = -rcp(lerp(7.5, 4.4, saturate(SharpenStrength)));
    float3 w = amp * peak;
    float3 sharp = saturate(((b + d + f + h) * w + e) / (1.0 + 4.0 * w));

    // Fine detail recovery at source scale
    float3 avgSrc = 0.25 * (
        SourceTex.SampleLevel(LinearClamp, uv + float2(-px.x, 0), 0).rgb +
        SourceTex.SampleLevel(LinearClamp, uv + float2( px.x, 0), 0).rgb +
        SourceTex.SampleLevel(LinearClamp, uv + float2(0, -px.y), 0).rgb +
        SourceTex.SampleLevel(LinearClamp, uv + float2(0,  px.y), 0).rgb
    );
    float3 micro = clamp(sharp - avgSrc, -0.15, 0.15);
    sharp = saturate(sharp + micro * ClarityBoost);

    return float4(sharp, 1.0);
}
";

        // 6 Built-in 4K-crisp Procedural GPU Live Wallpapers (zero RAM/disk bloat!)
        public const string ProceduralPS = @"
cbuffer RenderParams : register(b0) {
    float2 OutputSize;
    float2 SourceSize;
    float  Time;
    float  SharpenStrength;
    float  BicubicEnabled;
    float  ClarityBoost;
    float  Brightness;
    float  Contrast;
    float  Saturation;
    float  HueRadians;
    float  BlurAmount;
    float  VignetteAmount;
    float  FadeAlpha;
    float  FillMode;
    float2 MouseNorm;
    float  ParallaxStrength;
    float  BreathingEnabled;
    float  ParticleType;
    float  ParticleIntensity;
    float  AudioVizMode;
    float  AudioEnergy;
    float  SplitCompare;
    float  SplitPos;
    float  ShaderPresetId; // 0=Aurora, 1=Cyberpunk, 2=Nebula, 3=Silk, 4=Rainy, 5=Starfield
    float  Padding0;
    float4 AudioBands[8];
};

float getBand(int idx) {
    idx = clamp(idx, 0, 31);
    float4 v = AudioBands[idx >> 2];
    int c = idx & 3;
    if (c == 0) return v.x;
    if (c == 1) return v.y;
    if (c == 2) return v.z;
    return v.w;
}

float hash21(float2 p) {
    p = frac(p * float2(127.1, 311.7));
    p += dot(p, p + 34.5);
    return frac(p.x * p.y);
}

float noise(float2 p) {
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = hash21(i);
    float b = hash21(i + float2(1.0, 0.0));
    float c = hash21(i + float2(0.0, 1.0));
    float d = hash21(i + float2(1.0, 1.0));
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

float fbm(float2 p) {
    float v = 0.0;
    float a = 0.5;
    float2x2 rot = float2x2(0.80, 0.60, -0.60, 0.80);
    [unroll]
    for (int i = 0; i < 5; i++) {
        v += a * noise(p);
        p = mul(rot, p) * 2.02;
        a *= 0.5;
    }
    return v;
}

float3 RotateHue(float3 col, float angle) {
    if (abs(angle) < 0.001) return col;
    float3 k = float3(0.57735, 0.57735, 0.57735);
    float cosA = cos(angle);
    return col * cosA + cross(k, col) * sin(angle) + k * dot(k, col) * (1.0 - cosA);
}

// 0: Aurora Borealis over arctic mountains & mirror lake
float3 RenderAurora(float2 uv, float aspect) {
    float2 p = float2((uv.x - 0.5) * aspect, 1.0 - uv.y);
    p.x -= MouseNorm.x * ParallaxStrength * 0.08;
    p.y += MouseNorm.y * ParallaxStrength * 0.04;

    float horizon = 0.28;
    bool isLake = p.y < horizon;
    float2 skyP = p;
    if (isLake) {
        float ry = horizon + (horizon - p.y) * 1.15;
        skyP = float2(p.x + sin(ry * 45.0 + Time * 2.5) * 0.006, ry);
    }

    // Deep arctic night gradient
    float3 sky = lerp(float3(0.02, 0.07, 0.14), float3(0.01, 0.02, 0.06), saturate((skyP.y - horizon) * 1.6));

    // Crisp organically jittered stars
    float2 starPos = skyP * 68.0;
    float2 starCell = floor(starPos);
    float sr = hash21(starCell);
    if (sr > 0.945 && skyP.y > horizon + 0.04) {
        float2 jitter = (float2(frac(sr * 19.31), frac(sr * 57.17)) - 0.5) * 0.72;
        float2 sf = frac(starPos) - 0.5 - jitter;
        float twinkle = 0.50 + 0.50 * sin(Time * (1.8 + sr * 4.5) + sr * 100.0);
        float sz = 0.08 + 0.14 * frac(sr * 31.7);
        sky += float3(0.85, 0.93, 1.0) * smoothstep(sz, 0.01, length(sf)) * twinkle * 0.95;
    }

    // Volumetric Aurora Curtains
    float3 aurora = 0.0;
    [unroll]
    for (int i = 0; i < 4; i++) {
        float fi = (float)i;
        float x = skyP.x * (1.3 + fi * 0.35) + Time * (0.07 + fi * 0.025);
        float wave = sin(x * 2.3 + sin(x * 1.1 - Time * 0.35)) * 0.11 + fbm(float2(x * 1.6, Time * 0.12 + fi)) * 0.18;
        float bandY = 0.50 + fi * 0.075 + wave;
        float dist = skyP.y - bandY;
        float curtain = exp(-abs(dist) * (10.0 - fi)) * smoothstep(-0.12, 0.02, dist) * smoothstep(0.45, 0.0, dist);
        float rays = 0.65 + 0.35 * sin(skyP.x * 38.0 + fi * 5.0 + fbm(float2(skyP.x * 6.0, Time * 0.25)) * 8.0);
        float3 c1 = float3(0.08, 0.95, 0.58);
        float3 c2 = float3(0.22, 0.65, 1.0);
        float3 c3 = float3(0.65, 0.25, 0.95);
        float3 ribbonCol = lerp(c1, lerp(c2, c3, saturate(dist * 3.5 + fi * 0.18)), saturate(dist * 4.5 + 0.2));
        aurora += ribbonCol * curtain * rays * (0.52 + saturate(AudioEnergy) * 0.22);
    }

    float3 col = sky + aurora;

    // Distant pine/mountain silhouette
    float m1 = horizon + 0.02 + fbm(float2(p.x * 2.8 + 1.5, 0.4)) * 0.16;
    float m2 = horizon + 0.005 + fbm(float2(p.x * 5.4 - 2.1, 1.7)) * 0.095;
    if (!isLake && p.y < m1) {
        col = lerp(float3(0.015, 0.035, 0.06), aurora * 0.09, 0.35);
    }
    if (!isLake && p.y < m2) {
        col = float3(0.008, 0.014, 0.025);
    }
    if (isLake) {
        col *= 0.68;
        col += float3(0.01, 0.04, 0.06) * (1.0 - (horizon - p.y) * 2.5);
    }
    return saturate(col);
}

// 1: Cyberpunk Synthwave Horizon (audio-reactive)
float3 RenderCyberpunk(float2 uv, float aspect) {
    float2 p = float2((uv.x - 0.5) * aspect, 1.0 - uv.y);
    p.x -= MouseNorm.x * ParallaxStrength * 0.08;
    float horizon = 0.44;
    float3 col = 0.0;

    if (p.y >= horizon) {
        float h = (p.y - horizon) / (1.0 - horizon);
        col = lerp(float3(0.95, 0.18, 0.55), float3(0.04, 0.02, 0.14), pow(h, 0.58));
        col += float3(0.18, 0.04, 0.28) * exp(-h * 3.0);

        // Synthwave Sun with horizontal scanlines
        float2 sunPos = float2(0.0, horizon + 0.19);
        float sunR = 0.20 + saturate(AudioEnergy) * 0.015;
        float d = length(p - sunPos);
        if (d < sunR) {
            float sy = saturate((p.y - (sunPos.y - sunR)) / (2.0 * sunR));
            float3 sunCol = lerp(float3(1.0, 0.12, 0.48), float3(1.0, 0.88, 0.24), sy);
            float stripe = sin((p.y - horizon) * 155.0 - Time * 2.0);
            float cut = step(0.15, sy) * step(stripe, lerp(0.85, -0.65, sy));
            col = lerp(col, sunCol, 1.0 - cut * (1.0 - smoothstep(0.55, 0.85, sy)));
        }
        col += float3(1.0, 0.22, 0.55) * exp(-d * 5.5) * 0.45;

        // Organically jittered stars (masked behind the sun)
        float2 sp = p * 56.0;
        float2 sc = floor(sp);
        float sr = hash21(sc);
        if (sr > 0.945 && h > 0.22 && d > sunR * 1.04) {
            float2 sj = (float2(frac(sr * 23.7), frac(sr * 71.3)) - 0.5) * 0.72;
            float tw = 0.55 + 0.45 * sin(Time * 2.5 + sr * 80.0);
            col += float3(0.92, 0.96, 1.0) * smoothstep(0.16, 0.01, length(frac(sp) - 0.5 - sj)) * tw * 0.85;
        }

        // Neon mountain ridge
        float ridge = horizon + (0.02 + 0.11 * abs(sin(p.x * 2.5)) * fbm(float2(p.x * 4.5, 2.0))) * smoothstep(0.12, 0.48, abs(p.x));
        if (p.y < ridge) {
            float rim = smoothstep(0.008, 0.0, ridge - p.y);
            col = float3(0.03, 0.015, 0.08) + float3(0.15, 0.95, 1.0) * rim * 1.2;
        }
    } else {
        // Infinite perspective neon laser grid
        float z = 0.28 / max(horizon - p.y, 0.008);
        float gx = p.x * z;
        float gz = z - Time * 2.8;
        float lineX = abs(frac(gx * 0.85 + 0.5) - 0.5) / max(fwidth(gx * 0.85), 0.015);
        float lineZ = abs(frac(gz * 0.55 + 0.5) - 0.5) / max(fwidth(gz * 0.55), 0.015);
        float grid = 1.0 - min(min(lineX, lineZ), 1.0);
        float fade = exp(-z * 0.075);
        float3 ground = lerp(float3(0.02, 0.01, 0.06), float3(0.24, 0.04, 0.24), exp(-(horizon - p.y) * 9.0));
        float3 gridCol = lerp(float3(0.95, 0.15, 0.72), float3(0.12, 0.92, 1.0), 0.5 + 0.5 * sin(gx * 0.4));
        col = ground + gridCol * grid * fade * (1.25 + saturate(AudioEnergy) * 0.6);
    }

    // Horizon glow beam
    col += float3(1.0, 0.28, 0.75) * exp(-abs(p.y - horizon) * 35.0) * 0.75;
    return saturate(col);
}

// 2: Deep Cosmic Nebula
float3 RenderNebula(float2 uv, float aspect) {
    float2 p = float2((uv.x - 0.5) * aspect, uv.y - 0.5);
    p -= MouseNorm * ParallaxStrength * 0.09;

    float t = Time * 0.06;
    float2 q = float2(fbm(p * 2.2 + float2(t, -t * 0.7)), fbm(p * 2.2 + float2(4.2 - t * 0.5, 1.8)));
    float f = fbm(p * 2.6 + q * 1.9 + float2(t * 0.5, t * 0.3));
    float f2 = fbm(p * 4.5 - q * 1.4 - t * 0.4);

    float3 col = float3(0.014, 0.018, 0.045);
    col = lerp(col, float3(0.26, 0.08, 0.52), smoothstep(0.18, 0.65, f));
    col = lerp(col, float3(0.06, 0.54, 0.82), smoothstep(0.32, 0.78, f2 * q.x * 1.75));
    col += float3(1.0, 0.36, 0.62) * pow(smoothstep(0.45, 0.92, f * q.y * 1.65), 1.8) * 0.95;
    col += float3(0.38, 0.88, 1.0) * pow(smoothstep(0.55, 0.95, f2), 2.4) * (0.72 + saturate(AudioEnergy) * 0.35);

    // Multi-layer parallax starfield
    [unroll]
    for (int l = 0; l < 3; l++) {
        float fl = (float)l;
        float scale = 28.0 + fl * 26.0;
        float2 sp = (p + MouseNorm * ParallaxStrength * (0.02 * (fl + 1.0)) + float2(Time * 0.004 * (fl + 1.0), 0.0)) * scale;
        float2 id = floor(sp);
        float2 fr = frac(sp) - 0.5;
        float r = hash21(id + fl * 31.7);
        if (r > 0.935) {
            float2 off = float2(frac(r * 19.1) - 0.5, frac(r * 47.3) - 0.5) * 0.55;
            float d = length(fr - off);
            float tw = 0.6 + 0.4 * sin(Time * (1.8 + r * 4.0) + r * 50.0);
            float3 sCol = lerp(float3(0.75, 0.88, 1.0), float3(1.0, 0.85, 0.72), frac(r * 13.3));
            col += sCol * (smoothstep(0.18, 0.01, d) + exp(-d * 20.0) * 0.45) * tw * (0.95 - fl * 0.22);
        }
    }
    return saturate(col);
}

// 3: Liquid Iridescent Silk (ultra-clean minimalist)
float3 RenderSilk(float2 uv, float aspect) {
    float2 p = float2((uv.x - 0.5) * aspect, uv.y - 0.5);
    p -= MouseNorm * ParallaxStrength * 0.06;
    float t = Time * 0.28;

    [unroll]
    for (int i = 1; i <= 4; i++) {
        float fi = (float)i;
        p.x += 0.32 / fi * sin(fi * 2.8 * p.y + t + 0.4 * fi);
        p.y += 0.28 / fi * cos(fi * 2.4 * p.x - t * 0.85 + 0.6 * fi);
    }

    float wave = sin(p.x * 3.1 + p.y * 2.6 + t * 0.5);
    float sheen = pow(0.5 + 0.5 * sin(p.x * 5.0 - p.y * 4.0), 3.0);

    float3 cDeep = float3(0.03, 0.05, 0.12);
    float3 cCyan = float3(0.06, 0.54, 0.78);
    float3 cViolet = float3(0.46, 0.18, 0.78);
    float3 cCoral = float3(0.88, 0.34, 0.62);

    float3 col = lerp(cDeep, cCyan, 0.5 + 0.5 * wave);
    col = lerp(col, cViolet, smoothstep(-0.3, 0.8, sin(p.y * 3.0 - t * 0.4)));
    col = lerp(col, cCoral, sheen * 0.42);
    col += float3(0.65, 0.88, 1.0) * pow(sheen, 3.0) * (0.28 + saturate(AudioEnergy) * 0.18);
    return saturate(col);
}

// 4: Midnight Rainy Bokeh Window
float3 RenderRainy(float2 uv, float aspect) {
    float2 p = float2(uv.x * aspect, uv.y);

    // Rich neon rain city bokeh background
    float3 bg = lerp(float3(0.04, 0.06, 0.14), float3(0.02, 0.025, 0.06), uv.y);
    [unroll]
    for (int i = 0; i < 14; i++) {
        float fi = (float)i;
        float2 center = float2(frac(sin(fi * 78.23 + 1.2) * 43758.5) * aspect, 0.14 + 0.72 * frac(sin(fi * 19.91 + 0.5) * 19432.1));
        center.x += sin(Time * 0.14 + fi) * 0.03 - MouseNorm.x * ParallaxStrength * 0.05;
        float r = 0.08 + 0.12 * frac(fi * 0.43);
        float d = length(p - center);
        float bokeh = smoothstep(r, r * 0.38, d) * (0.52 + 0.48 * smoothstep(r * 0.45, r * 0.90, d));
        float3 bCol = (i % 3 == 0) ? float3(1.0, 0.52, 0.22)
                    : (i % 3 == 1) ? float3(0.16, 0.80, 1.0)
                                   : float3(0.95, 0.28, 0.68);
        bg += bCol * bokeh * (0.38 + 0.10 * sin(Time * 0.9 + fi));
    }

    // Glossy sliding raindrops + wet trails down window glass
    float3 rainFx = 0.0;
    [unroll]
    for (int layer = 0; layer < 2; layer++) {
        float fl = (float)layer;
        float2 grid = float2(8.5 + fl * 6.5, 2.2 + fl * 1.4);
        float2 st = p * grid;
        float colId = floor(st.x);
        float colRnd = hash21(float2(colId, fl * 17.3));
        float speed = 0.35 + 0.45 * colRnd;
        st.y -= Time * speed + colRnd * 14.0;
        float2 id = floor(st);
        float2 f = frac(st) - 0.5;
        float rnd = hash21(id + fl * 53.7);
        if (rnd > 0.46) {
            float xOff = (frac(rnd * 29.1) - 0.5) * 0.48 + sin(st.y * 1.8 + rnd * 12.0) * 0.08;
            float yOff = (frac(rnd * 61.7) - 0.5) * 0.35;
            float2 dp = float2(f.x - xOff, (f.y - yOff) * 2.2);
            float d = length(dp);
            float drop = smoothstep(0.22, 0.06, d);
            // Glossy top-left rim + refracted lower bright caustic
            float hi = smoothstep(0.10, 0.01, length(dp - float2(-0.05, -0.07))) * drop;
            float bot = smoothstep(0.15, 0.02, length(dp - float2(0.03, 0.08))) * drop;
            // Thin wet trail above sliding drop
            float trailX = abs(f.x - xOff);
            float trail = smoothstep(0.055, 0.008, trailX) * smoothstep(yOff, yOff - 0.48, f.y) * smoothstep(yOff - 0.55, yOff - 0.12, f.y) * 0.22;
            rainFx += (bg * 1.45 + float3(0.45, 0.78, 1.0)) * (bot * 0.55 + trail) + float3(0.95, 0.98, 1.0) * hi * 0.65;
        }
    }

    return saturate(bg + rainFx);
}

// 5: Zen Bokeh Drift
float3 RenderStarfield(float2 uv, float aspect) {
    float2 p = float2((uv.x - 0.5) * aspect, uv.y - 0.5);
    p -= MouseNorm * ParallaxStrength * 0.07;

    float3 col = lerp(float3(0.025, 0.035, 0.075), float3(0.07, 0.04, 0.12), uv.y);
    // Soft volumetric diagonal light beam
    float ray = exp(-abs(p.x * 0.7 + p.y * 0.9 - 0.12 * sin(Time * 0.25)) * 4.5);
    col += float3(0.15, 0.35, 0.65) * ray * 0.35;

    [unroll]
    for (int layer = 0; layer < 3; layer++) {
        float fl = (float)layer;
        float scale = 3.8 + fl * 3.2;
        float2 st = p * scale + float2(Time * (0.09 + fl * 0.04), -Time * (0.06 + fl * 0.03));
        float2 id = floor(st);
        float2 f = frac(st) - 0.5;
        float r = hash21(id + fl * 27.3);
        if (r > 0.52) {
            float2 off = float2(sin(Time * 0.5 + r * 20.0), cos(Time * 0.45 + r * 31.0)) * 0.26;
            float rad = 0.12 + 0.16 * frac(r * 7.1);
            float d = length(f - off);
            float orb = smoothstep(rad, rad * 0.12, d);
            float3 oCol = lerp(float3(0.28, 0.85, 1.0), float3(0.95, 0.55, 0.88), frac(r * 13.7));
            col += oCol * orb * (0.38 - fl * 0.08) * (0.75 + 0.25 * sin(Time + r * 12.0));
        }
    }
    return saturate(col);
}

float3 ApplyAudioVizSimple(float3 col, float2 uv) {
    int mode = (int)(AudioVizMode + 0.5);
    if (mode == 1) {
        float bx = (uv.x - 0.12) / 0.76;
        if (bx >= 0.0 && bx <= 1.0 && uv.y > 0.72) {
            float fIdx = bx * 32.0;
            int idx = clamp((int)floor(fIdx), 0, 31);
            float cell = frac(fIdx);
            float barH = 0.01 + saturate(getBand(idx)) * 0.21;
            float fb = 0.95 - uv.y;
            if (fb >= 0.0 && fb <= barH && cell > 0.18 && cell < 0.82) {
                float3 bc = lerp(float3(0.18, 0.85, 1.0), float3(0.82, 0.42, 1.0), fb / max(barH, 0.001));
                col = lerp(col, bc, 0.8);
            }
        }
    } else if (mode == 2) {
        float2 edge = abs(uv - 0.5) * 2.0;
        float rim = pow(saturate(max(edge.x, edge.y)), 4.0);
        col = saturate(col + float3(0.22, 0.75, 1.0) * rim * saturate(AudioEnergy) * 0.4);
    } else if (mode == 3) {
        float fIdx = uv.x * 31.0;
        int i0 = clamp((int)floor(fIdx), 0, 31);
        float v = lerp(getBand(i0), getBand(min(i0 + 1, 31)), frac(fIdx));
        float d = abs(uv.y - (0.88 - v * 0.14));
        col = saturate(col + float3(0.25, 0.9, 1.0) * (exp(-d * 220.0) + exp(-d * 38.0) * 0.4));
    }
    return col;
}

float4 PSMain(float4 pos : SV_POSITION, float2 uv : TEXCOORD0) : SV_TARGET {
    float aspect = OutputSize.x / max(OutputSize.y, 1.0);
    int preset = (int)(ShaderPresetId + 0.5);
    float3 col;
    if (preset == 0) col = RenderAurora(uv, aspect);
    else if (preset == 1) col = RenderCyberpunk(uv, aspect);
    else if (preset == 2) col = RenderNebula(uv, aspect);
    else if (preset == 3) col = RenderSilk(uv, aspect);
    else if (preset == 4) col = RenderRainy(uv, aspect);
    else col = RenderStarfield(uv, aspect);

    // Color grading
    col = (col - 0.5) * Contrast + 0.5;
    col *= Brightness;
    float lum = dot(col, float3(0.299, 0.587, 0.114));
    col = lerp(float3(lum, lum, lum), col, Saturation);
    col = RotateHue(col, HueRadians);
    col = saturate(col);

    if (VignetteAmount > 0.001) {
        float2 d = uv - 0.5;
        col *= saturate(1.0 - dot(d, d) * (1.8 * VignetteAmount));
    }

    col = ApplyAudioVizSimple(col, uv);
    col *= saturate(FadeAlpha);
    return float4(col, 1.0);
}
";
    }
}
