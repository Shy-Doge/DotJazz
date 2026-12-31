
      // ---------- ASCII KOI POND ----------
      // One of the selectable backdrops (Settings ▸ Background ▸ Koi pond). A pond
      // rendered entirely in monospace text: a drifting flow field picks glint and
      // ripple glyphs, and a handful of koi swim wandering paths over it, each one
      // a head glyph pointed along its heading with a tilde body laid along the
      // trail it just swam. Clicking the water throws an expanding ring through the
      // glyph field — and the nearby fish dart away from where you clicked.
      //
      // Rendering is three textContent writes per tick (water + two koi-colour
      // layers), no DOM churn — the whole pond is ~20k characters, so HTML parsing
      // per frame is the one thing it cannot afford. The tick runs at ~22 fps: a
      // pond this size has no reason to breathe at 60.
      //
      // Grid metrics are measured from a probe glyph, not assumed — whatever
      // monospace the font stack actually settled on is the grid that gets drawn.
      window.DotJazzBg = (function () {
        const host = document.querySelector('.koi-pond');
        if (!host) return { set: function () {}, click: function () { return false; },
                            feed: function () { return false; }, setDensity: function () {},
                            setMotion: function () {} };
        // Paint order IS the layer order: water below, the fish's three skin
        // layers over it, lily pads over the fish, blooms on the pads, food on
        // top (it falls INTO the scene but is the one thing you watch). One
        // flat colour per layer keeps a frame to seven textContent writes.
        const LAYERS = ['koi-water', 'koi-white', 'koi-warm',
                        'koi-dark', 'koi-pad', 'koi-bloom', 'koi-food'];
        const el = {}, buf = {};
        for (const name of LAYERS) { el[name] = host.querySelector('.' + name); buf[name] = []; }
        // Temporal stabiliser for the fish layers: every glyph change must
        // persist for two frames before it lands on screen. Single-frame
        // flips — colour flicker along a swimming tail, a halo cell blinking
        // — never survive; real motion pays a 33 ms delay nobody can see,
        // and the trailing edge lags one frame like free motion blur.
        const HOLDOFF = ['koi-white', 'koi-warm', 'koi-dark'];
        const disp = {}, pend = {}, pcount = {};
        function stabilise(name) {
          const b = buf[name], d = disp[name];
          if (!d) return b;
          const p = pend[name], c = pcount[name];
          for (let i = 0, n = b.length; i < n; i++) {
            const v = b[i];
            if (v === d[i]) { c[i] = 0; continue; }
            if (p[i] === v) { if (++c[i] >= 2) { d[i] = v; c[i] = 0; } }
            else { p[i] = v; c[i] = 1; }
          }
          return d;
        }
        const reduceMotion = matchMedia('(prefers-reduced-motion: reduce)');
        // Motion preference: the OS signal plus an in-app override, because
        // some browsers (Chromium on Linux, historically) never forward the
        // desktop's "reduce animations" toggle — the pond should obey either
        // way, so Settings ▸ Background keeps a manual switch. The engine
        // reads the saved choice from the settings blob at boot, so the very
        // first frame already respects it.
        let motionPref = 'auto';
        try {
          const s = JSON.parse(localStorage.getItem('dotjazz.studio.settings') || 'null');
          if (s && (s.Motion === 'full' || s.Motion === 'reduced')) motionPref = s.Motion;
        } catch (e) { }
        const stillness = () => motionPref === 'reduced' ||
                                (motionPref === 'auto' && reduceMotion.matches);

        let mode = document.documentElement.classList.contains('bg-koi') ? 'koi'
                 : document.documentElement.classList.contains('bg-off') ? 'off' : 'grid';
        // Fixed timestep: the single most important line for smoothness. With a
        // variable dt the sines advance by whatever the frame took, and the
        // whole pond visibly stutters at anything but a perfect 60. One clock
        // tick per render, always the same size.
        const STEP = 1 / 30;
        let raf = 0, t = 0, last = 0, acc = 0;
        let cols = 0, rows = 0, cw = 6.6, ch = 16.5;
        let density = 5;
        let energy = new Float32Array(0);
        const ripples = [];   // {x, y, r} in px; r grows, amplitude fades with it
        const koi = [];
        const pads = [];
        const food = [];      // {x, y, life} in cell units
        const FLAT = [' ', '·', '~', '≈'];

        function measure() {
          let p = host.querySelector('.koi-probe');
          if (!p) {
            p = document.createElement('span');
            p.className = 'koi-probe';
            p.textContent = '0'.repeat(100);
            host.appendChild(p);
          }
          const r = p.getBoundingClientRect();
          if (r.width > 0) { cw = r.width / 100; ch = r.height; }
        }

        // ---- patch noise ----
        // The koi's colour patches must stick to the BODY as it swims, not to
        // the water it passes over, so the noise is sampled in (along-body,
        // across-body) coordinates hashed by the fish's own seed.
        function hash(a, b, c) {
          const h = Math.sin(a * 127.1 + b * 311.7 + c * 74.7) * 43758.5453;
          return h - Math.floor(h);
        }
        function vnoise(x, y, s) {
          const xi = Math.floor(x), yi = Math.floor(y);
          const xf = x - xi, yf = y - yi;
          const u = xf * xf * (3 - 2 * xf), v = yf * yf * (3 - 2 * yf);
          return hash(xi, yi, s) * (1 - u) * (1 - v) + hash(xi + 1, yi, s) * u * (1 - v)
               + hash(xi, yi + 1, s) * (1 - u) * v + hash(xi + 1, yi + 1, s) * u * v;
        }

        // Body outline, fraction of length → fraction of max width: blunt snout,
        // shouldered, waist to a thin peduncle, then the tail fan opens out and
        // tapers off.
        function profile(u) {
          if (u < 0.10) return 0.40 + (u / 0.10) * 0.52;
          if (u < 0.28) return 0.92 + Math.sin((u - 0.10) / 0.18 * Math.PI) * 0.08;
          if (u < 0.62) return 1.0 - (u - 0.28) / 0.34 * 0.45;
          if (u < 0.80) return 0.55 - (u - 0.62) / 0.18 * 0.38;
          if (u < 0.93) return 0.17 + (u - 0.80) / 0.13 * 0.70;
          return 0.87 - (u - 0.93) / 0.07 * 0.82;
        }

        // Koi come in vendor varieties: white-and-red kōhaku, ink-dappled sanke,
        // all-gold ōgon, and the dark karasu. Pads drift along, some in bloom.
        function seed() {
          if (!cols) return;
          while (koi.length < density) {
            const f = {
              x: 4 + Math.random() * (cols - 8),
              y: 4 + Math.random() * (rows - 8),
              h: Math.random() * Math.PI * 2,
              spd: 12 + Math.random() * 14,           // px/s — big koi don't dart
              len: 15 + Math.round(Math.random() * 6),// body length, characters
              kind: koi.length % 4,
              seed: Math.random() * 100,
              ph: Math.random() * 6.28, ph2: Math.random() * 6.28,
              boost: 0, trail: [], flee: null,
            };
            // Pre-fill the trail behind the head: the body is drawn FROM the
            // trail, so without this a freshly seeded fish has nothing to be
            // until it has swum its own length — and a still frame is blank.
            for (let j = 250; j >= 1; j--) {
              f.trail.push(f.x - Math.cos(f.h) * j * 1.1 / cw,
                           f.y - Math.sin(f.h) * j * 1.1 / ch);
            }
            koi.push(f);
          }
          koi.length = density;
          const padsWant = Math.max(3, Math.min(16, Math.round(density * 1.7)));
          while (pads.length < padsWant) pads.push({
            x: Math.random() * cols, y: Math.random() * rows,
            r: Math.random() < 0.35 ? 16 + Math.random() * 10 : 30 + Math.random() * 26, // px
            vx: (Math.random() - 0.5) * 4, vy: (Math.random() - 0.5) * 4,
            flower: Math.random() < 0.55,
          });
          pads.length = padsWant;
        }

        function resize() {
          measure();
          const c = Math.ceil(innerWidth / cw) + 1, r = Math.ceil(innerHeight / ch) + 1;
          if (c === cols && r === rows) return;
          cols = c; rows = r;
          energy = new Float32Array(cols * rows);
          for (const name of LAYERS) buf[name] = new Array(cols * rows);
          for (const name of HOLDOFF) {
            disp[name] = new Array(cols * rows).fill(' ');
            pend[name] = new Array(cols * rows).fill(' ');
            pcount[name] = new Int8Array(cols * rows);
          }
          seed();
        }

        function step(dt) {
          t += dt;
          for (const f of koi) {
            // Food first: a pellet in reach outranks everything, and the fish
            // commits — steady turn onto it, speeding up, until it eats.
            let bait = null, best = 1000 * 1000;
            for (const fd of food) {
              const ddx = (fd.x - f.x) * cw, ddy = (fd.y - f.y) * ch, d = ddx * ddx + ddy * ddy;
              if (d < best) { best = d; bait = fd; }
            }
            if (bait) {
              let d = Math.atan2((bait.y - f.y) * ch, (bait.x - f.x) * cw) - f.h;
              while (d > Math.PI) d -= 2 * Math.PI;
              while (d < -Math.PI) d += 2 * Math.PI;
              f.h += Math.max(-5.5 * dt, Math.min(5.5 * dt, d));
              f.boost = Math.max(f.boost, 0.9);
              if (best < (cw * 1.7) * (cw * 1.7)) {
                food.splice(food.indexOf(bait), 1);
                ripples.push({ x: bait.x * cw, y: bait.y * ch, r: 0 });  // the splash
                f.boost = 1.2;
              }
            } else if (f.flee) {
              // A left click started a panic: run away from where it landed,
              // at a full sprint, for a second and a half — long enough to
              // clear the area, not long enough to look mechanical.
              f.flee.t -= dt;
              if (f.flee.t <= 0) f.flee = null;
              else {
                let d = Math.atan2(f.y - f.flee.y, f.x - f.flee.x) - f.h;
                while (d > Math.PI) d -= 2 * Math.PI;
                while (d < -Math.PI) d += 2 * Math.PI;
                f.h += Math.max(-4.5 * dt, Math.min(4.5 * dt, d));
                f.boost = Math.max(f.boost, 1.5 * Math.min(1, f.flee.t) + 0.5);
              }
            } else {
              // Wander: two detuned slow sines, kept gentle — a big koi carves
              // long lazy arcs, and a fast turn rate would coil the whole body
              // into a ball, since the outline is drawn FROM the trail.
              f.h += dt * (0.26 * Math.sin(t * 0.23 + f.ph) + 0.14 * Math.sin(t * 0.61 + f.ph2));
            }
            const m = 9;
            const ax = f.x < m ? 1 : f.x > cols - 1 - m ? -1 : 0;
            const ay = f.y < m * 0.6 ? 1 : f.y > rows - 1 - m * 0.6 ? -1 : 0;
            if (ax || ay) {
              let d = Math.atan2(ay, ax) - f.h;
              while (d > Math.PI) d -= 2 * Math.PI;
              while (d < -Math.PI) d += 2 * Math.PI;
              f.h += Math.max(-2.4 * dt, Math.min(2.4 * dt, d));
            }
            const s = f.spd * (1 + 0.5 * Math.sin(t * 0.5 + f.ph) + f.boost) * dt;
            f.boost = Math.max(0, f.boost - dt * 1.4);
            f.x += Math.cos(f.h) * s / cw;
            f.y += Math.sin(f.h) * s / ch;
            if (f.x < 0.5 || f.x > cols - 1.5) { f.h = -f.h; f.x = Math.min(Math.max(f.x, 0.5), cols - 1.5); }
            if (f.y < 0.5 || f.y > rows - 1.5) { f.h = Math.PI - f.h; f.y = Math.min(Math.max(f.y, 0.5), rows - 1.5); }
            f.trail.push(f.x, f.y);
            if (f.trail.length > 1200) f.trail.splice(0, f.trail.length - 1200);
            const gi = (Math.round(f.y) * cols + Math.round(f.x)) | 0;
            if (energy[gi] < 0.5) energy[gi] = 0.5;   // wake
          }
          // Separation: koi don't share water. Overlapping fish slide apart,
          // and one in another's forward cone banks away — they pass around
          // each other instead of through. (They still jostle at a feeding,
          // which is exactly right.)
          for (let i = 0; i < koi.length; i++) {
            for (let j = i + 1; j < koi.length; j++) {
              const A = koi[i], B = koi[j];
              const min = (A.len + B.len) * ch * 0.24;
              const dx = (B.x - A.x) * cw, dy = (B.y - A.y) * ch;
              const d = Math.hypot(dx, dy) || 0.01;
              if (d >= min) continue;
              const sh = (min - d) * 0.6 * dt;        // px of separation this step
              const px = dx / d, py = dy / d;
              A.x = Math.min(Math.max(A.x - px * sh / cw, 0.5), cols - 1.5);
              A.y = Math.min(Math.max(A.y - py * sh / ch, 0.5), rows - 1.5);
              B.x = Math.min(Math.max(B.x + px * sh / cw, 0.5), cols - 1.5);
              B.y = Math.min(Math.max(B.y + py * sh / ch, 0.5), rows - 1.5);
              const rel = Math.atan2(dy, dx);
              let da = rel - A.h;
              while (da > Math.PI) da -= 2 * Math.PI;
              while (da < -Math.PI) da += 2 * Math.PI;
              if (Math.abs(da) < 1.2) A.h -= (da < 0 ? -1 : 1) * (min - d) / min * 3.4 * dt;
              let db = rel + Math.PI - B.h;
              while (db > Math.PI) db -= 2 * Math.PI;
              while (db < -Math.PI) db += 2 * Math.PI;
              if (Math.abs(db) < 1.2) B.h -= (db < 0 ? -1 : 1) * (min - d) / min * 3.4 * dt;
            }
          }
          for (let i = food.length - 1; i >= 0; i--) {
            const fd = food[i];
            fd.life -= dt;
            fd.y += 0.55 * dt;                        // slow sink
            if (fd.life <= 0) food.splice(i, 1);
          }
          for (const p of pads) {
            p.x += p.vx * dt / cw; p.y += p.vy * dt / ch;
            if (p.x < -3) p.x = cols + 2; else if (p.x > cols + 3) p.x = -2;
            if (p.y < -4) p.y = rows + 3; else if (p.y > rows + 4) p.y = -3;
          }
          for (let i = ripples.length - 1; i >= 0; i--) {
            const rp = ripples[i];
            rp.r += dt * 260;
            const amp = 1 - rp.r / Math.max(innerWidth, innerHeight);
            if (amp <= 0) { ripples.splice(i, 1); continue; }
            const x0 = Math.max(0, Math.floor((rp.x - rp.r - 1) / cw));
            const x1 = Math.min(cols - 1, Math.ceil((rp.x + rp.r + 1) / cw));
            const y0 = Math.max(0, Math.floor((rp.y - rp.r - 1) / ch));
            const y1 = Math.min(rows - 1, Math.ceil((rp.y + rp.r + 1) / ch));
            for (let y = y0; y <= y1; y++) {
              const dyp = y * ch - rp.y;
              for (let x = x0; x <= x1; x++) {
                const dxp = x * cw - rp.x;
                if (Math.abs(Math.hypot(dxp, dyp) - rp.r) < 9) {
                  const gi = y * cols + x;
                  if (energy[gi] < amp) energy[gi] = amp;
                }
              }
            }
          }
        }

        // Spine: walk back along the trail sampling every half-column, then bend
        // each point sideways by a travelling sine — head nearly fixed, tail
        // sweeping. The sweep is deliberately slow: at the old rate it aliased
        // against the render tick into pure jitter.
        function spine(f) {
          const pts = [{ x: f.x, y: f.y, u: 0, h: f.h }];
          const bodyPx = f.len * ch, stepPx = cw * 0.5;
          let px = f.x, py = f.y, dacc = 0;
          for (let j = f.trail.length - 2; j >= 0 && pts[pts.length - 1].u < 1; j -= 2) {
            const x = f.trail[j], y = f.trail[j + 1];
            dacc += Math.hypot((x - px) * cw, (y - py) * ch);
            px = x; py = y;
            if (dacc >= stepPx) {
              dacc = 0;
              pts.push({ x, y, u: Math.min(1, pts.length * stepPx / bodyPx), h: f.h });
            }
          }
          for (let i = 1; i < pts.length; i++) {
            const p = pts[i], q = pts[i - 1];
            p.h = Math.atan2((p.y - q.y) * ch, (p.x - q.x) * cw);
            const sway = Math.sin(p.u * 5 - t * 2.8 + f.seed) * p.u * p.u * (0.7 + f.boost * 0.7) * ch;
            p.x += -Math.sin(p.h) * sway / cw;
            p.y += Math.cos(p.h) * sway / ch;
          }
          return pts;
        }

        // Stamp one koi: rows of blocks perpendicular to the spine, coloured by
        // patch noise into the three skin layers. The outline FADES rather than
        // ends — █ core, ▓ flanks, ░ halo a cell and a half beyond the body.
        // That fade is what makes the swim read smooth: a hard silhouette makes
        // every rounding step of the cell grid visible as a pop or a jump,
        // while a fuzzy one lets the grid slide underneath almost unseen (the
        // CSS glow then does the last of the work). Fins are dark stubs past
        // the shoulders; eyes two dots near the snout on the pale varieties.
        function stampKoi(f) {
          const pts = spine(f);
          if (pts.length < 4) return;
          const maxW = f.len * ch * 0.26;
          for (let i = 0; i < pts.length; i++) {
            const p = pts[i], u = p.u;
            const bodyHalf = profile(u) * maxW / 2;
            const halo = cw * 1.6;
            const sn = -Math.sin(p.h), cs = Math.cos(p.h);
            const tail = u > 0.80;
            for (let o = -bodyHalf - halo; o <= bodyHalf + halo + 0.01; o += cw) {
              const a = bodyHalf > 1 ? o / bodyHalf : o / halo;
              const col = Math.round(p.x + sn * o / cw), row = Math.round(p.y + cs * o / ch);
              // Low-frequency noise = few, LARGE patches, the way a real koi's
              // colouring comes in big blocks rather than confetti.
              const v = vnoise(u * 3.1, a * 1.5 + 4, f.seed);
              const v2 = vnoise(u * 6, a * 3 + 9, f.seed + 37);
              const ao = Math.abs(o);
              // Colour FADES, it does not switch. The layers are transparent
              // text stacked on the same grid, so a faint red '▒' painted over
              // a white '█' blends into pink right on the cell — the patch
              // edges get a real ramp (solid → ▓/▒ blend → base) for free,
              // and the eye reads colours bleeding into each other the way
              // they do on a real koi.
              const warmS = v > 0.66, warmF = !warmS && v > 0.54;
              const darkS = v2 > (f.kind === 1 ? 0.80 : 0.94);
              const darkF = !darkS && v2 > (f.kind === 1 ? 0.70 : 0.87);
              if (f.kind === 2) {                       // ōgon: solid gold, shade-modelled
                put(buf['koi-warm'], col, row,
                    ao > bodyHalf ? '░' : ao > bodyHalf * 0.62 ? '▓' : v > 0.5 ? '█' : '▓');
              } else if (f.kind === 3) {                // karasu: dark, mottled
                put(buf['koi-dark'], col, row,
                    ao > bodyHalf ? '░' : ao > bodyHalf * 0.62 ? '▒' : v > 0.45 ? '▓' : '▒');
              } else if (ao > bodyHalf) {               // halo: pale, tinted where colour is
                put(buf['koi-white'], col, row, '░');
                if (warmS || (warmF && v > 0.6)) put(buf['koi-warm'], col, row, '░');
              } else if (tail) {                        // translucent fan, colour drifting in
                // Shading keyed to (u, a) — body coordinates — not the screen
                // offset ao. The old ░/▒ ribs alternated on ao, and since the
                // tail sways a cell sideways, ao oscillated and the parity
                // strobed every frame. Body-keyed noise rides with the fish,
                // so the fin's shading is fixed even while it waves.
                const g = v > 0.66 ? '▓' : v > 0.40 ? '▒' : '░';
                put(buf['koi-white'], col, row, g);
                if (warmS) put(buf['koi-warm'], col, row, g);
                else if (warmF) put(buf['koi-warm'], col, row, '░');
                if (darkS) put(buf['koi-dark'], col, row, g);
              } else {                                  // the body: pale skin, blended patches
                const base = ao > bodyHalf * 0.62 ? '▓' : '█';
                put(buf['koi-white'], col, row, base);
                if (warmS) put(buf['koi-warm'], col, row, base);
                else if (warmF) put(buf['koi-warm'], col, row, base === '█' ? '▓' : '░');
                if (darkS) put(buf['koi-dark'], col, row, base);
                else if (darkF) put(buf['koi-dark'], col, row, base === '█' ? '▓' : '░');
              }
              if (u < 0.14 && f.kind < 2 && ao <= bodyHalf && Math.abs(Math.abs(a) - 0.48) < 0.20)
                put(buf['koi-dark'], col, row, '·');                // eyes
            }
            if (u > 0.24 && u < 0.34 && i % 2 === 0) {              // pectoral fins
              const spill = 1.7 - Math.abs(u - 0.29) * 16;
              if (spill > 0) for (const side of [1, -1]) {
                put(buf['koi-dark'],
                    Math.round(p.x + sn * side * (bodyHalf + spill * cw)),
                    Math.round(p.y + cs * side * (bodyHalf + spill * ch)), '▒');
              }
            }
          }
        }

        function stampPad(p) {
          const rpx = p.r;
          for (let dyc = -Math.ceil(rpx / ch); dyc <= Math.ceil(rpx / ch); dyc++) {
            const ypx = dyc * ch;
            const half = Math.sqrt(Math.max(0, rpx * rpx - ypx * ypx));
            const row = Math.round(p.y + dyc);
            for (let dxc = -Math.ceil(half / cw); dxc <= Math.ceil(half / cw); dxc++) {
              const xpx = dxc * cw, d = Math.hypot(xpx, ypx);
              const ang = Math.atan2(ypx, xpx);
              if (d < rpx * 0.55 && ang > -0.28 && ang < 0.85) continue;   // the V notch
              put(buf['koi-pad'], Math.round(p.x + dxc), row, d > rpx * 0.78 ? '░' : '▒');
            }
          }
          if (p.flower) put(buf['koi-bloom'], Math.round(p.x), Math.round(p.y) - 1, '❀');
        }

        // Water as drifting glints: three incommensurate slow waves pick where
        // a faint mark appears, the energy field (wakes, click rings) overrides
        // with busier glyphs. Deliberately sparse — the pond is furniture, the
        // koi are the picture. (A denser woven-current field was tried and
        // retired: it competed with the fish.)
        function renderWater(dec) {
          const W = buf['koi-water'];
          for (let y = 0, i = 0; y < rows; y++) {
            for (let x = 0; x < cols; x++, i++) {
              const e = energy[i] * dec;
              energy[i] = e;
              let v = Math.sin(x * 0.09 + t * 0.7) + Math.sin(y * 0.13 - t * 0.5)
                    + Math.sin((x * 0.55 + y * 0.85) * 0.07 + t * 0.35)
                    + 0.9 * Math.sin(x * 1.9 + y * 2.7 + t * 2.2);
              v = (v + 4.8) / 9.6;
              W[i] = e > 0.55 ? FLAT[3] : e > 0.14 ? FLAT[2] : v > 0.76 ? FLAT[1] : FLAT[0];
            }
          }
        }

        function render() {
          renderWater(Math.pow(0.955, 1));            // per fixed step
          for (const name of LAYERS) if (name !== 'koi-water') buf[name].fill(' ');
          for (const p of pads) stampPad(p);
          for (const f of koi) stampKoi(f);
          for (const fd of food)
            put(buf['koi-food'], Math.round(fd.x + 0.4 * Math.sin(t * 2 + fd.y)), Math.round(fd.y), '•');
          for (const name of LAYERS)
            el[name].textContent = flush(raf && HOLDOFF.includes(name) ? stabilise(name) : buf[name]);
        }
        // Rows joined with newlines — a flat join would be one 100k-pixel line,
        // which is to say a pond with no water in the viewport.
        function flush(b) {
          let s = '';
          for (let y = 0; y < rows; y++)
            s += b.slice(y * cols, y * cols + cols).join('') + '\n';
          return s;
        }
        function put(b, x, y, g) {
          if (x >= 0 && x < cols && y >= 0 && y < rows) b[y * cols + x] = g;
        }

        // Under stillness the loop survives only on user-initiated budget
        // (pulse below): ambient animation sleeps until the next gesture.
        function frame(now) {
          if (stillness() && now >= burstUntil) { raf = 0; last = 0; return; }
          raf = requestAnimationFrame(frame);
          if (!last) last = now;
          acc += (now - last) / 1000;
          last = now;
          if (acc < STEP) return;
          if (acc > 0.25) acc = STEP;                 // tab was hidden: don't catch up
          step(STEP);
          render();
          acc -= STEP;
        }

        function start() {
          if (raf || stillness()) return;
          last = 0;
          raf = requestAnimationFrame(frame);
        }

        // Under reduced motion the pond still answers to a hand: a click or
        // a feeding runs the simulation for a few seconds and settles again.
        // Motion you asked for is allowed to play; motion that merely
        // shimmers at you is not.
        let burstUntil = 0;
        function pulse(ms) {
          burstUntil = Math.max(burstUntil, performance.now() + ms);
          if (mode === 'koi' && !raf) { last = 0; raf = requestAnimationFrame(frame); }
        }

        function set(name) {
          name = name === 'koi' || name === 'off' ? name : 'grid';
          if (name === mode) return;
          mode = name;
          const cls = document.documentElement.classList;
          cls.toggle('bg-koi', name === 'koi');
          cls.toggle('bg-off', name === 'off');
          if (name === 'koi') { resize(); render(); start(); }
          else if (raf) { cancelAnimationFrame(raf); raf = 0; }
        }

        // Settings ▸ Koi count. Adds or removes fish on the spot — existing
        // ones keep their bodies, memories, and grudges.
        function setDensity(n) {
          density = Math.max(2, Math.min(14, n | 0));
          if (mode === 'koi') { seed(); render(); }
        }

        // Returns true when the pond absorbed the click (so the caller's grid-ring
        // spawn must not run): the ripple goes into the energy field instead, and
        // every fish within reach bolts in the opposite direction.
        function click(x, y) {
          if (mode !== 'koi') return mode === 'off';
          ripples.push({ x: x, y: y, r: 0 });
          pulse(2600);
          for (const f of koi) {
            // Not just a startle — a panic. Every fish in a wide radius turns
            // and sprints away from the splash for as long as it takes to get
            // clear. (They will still detour for food; koi priorities.)
            if (Math.hypot((f.x - x / cw) * cw, (f.y - y / ch) * ch) < 460) {
              f.flee = { x: x / cw, y: y / ch, t: 1.4 + Math.random() * 0.6 };
              f.boost = Math.max(f.boost, 1.6);
            }
          }
          return true;
        }

        // Right click = feeding: a pinch of pellets drops where you pointed,
        // drifting and slowly sinking, and every fish that spots one turns in
        // and eats it. Uneaten pellets sink out after a while (the pond has
        // standards, not a drain — they simply fade).
        function feed(x, y) {
          if (mode !== 'koi') return false;
          const n = 4 + (Math.random() * 3 | 0);
          for (let i = 0; i < n; i++)
            food.push({ x: x / cw + (Math.random() - 0.5) * 3,
                        y: y / ch + (Math.random() - 0.5) * 1.6,
                        life: 7 + Math.random() * 4 });
          pulse(4000);
          return true;
        }

        if (mode === 'koi') { resize(); render(); start(); }
        addEventListener('resize', () => { if (mode === 'koi') { resize(); render(); } });
        if (document.fonts) document.fonts.ready.then(() => {
          if (mode === 'koi') { cols = 0; resize(); render(); }
        });
        // Settings ▸ Motion. Keeps the running engine in step with the modal
        // (the boot path needs nothing: motionPref is read from the blob).
        function setMotion(pref) {
          motionPref = pref === 'full' || pref === 'reduced' ? pref : 'auto';
          if (mode !== 'koi') return;
          if (stillness()) { if (raf) { cancelAnimationFrame(raf); raf = 0; } render(); }
          else start();
        }

        reduceMotion.addEventListener('change', () => {
          if (stillness() && raf) { cancelAnimationFrame(raf); raf = 0; }
          else if (!stillness()) start();
        });

        return { set: set, click: click, feed: feed, setDensity: setDensity,
                 setMotion: setMotion };
      })();
