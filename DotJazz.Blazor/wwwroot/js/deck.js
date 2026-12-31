
      // Press-triggered effects — Ripples, SingleOn and SingleOff — all animate from a
      // keypress instead of looping, so they share one hook and one timing model.
      //
      // Web Animations rather than a CSS class because a CSS animation is one
      // restartable thing per element — a second press would restart the first.
      // Independent animation objects are what stacking needs, and opacity composes
      // between them with composite:'add'. That is also why app.css parks the resting
      // opacity at 0 for the dark-at-rest effects: add means base + light.
      //
      // Ripples travels one board-width per crossing, and the flash scales with it so
      // the ring keeps its width. That crossing range is deliberately much narrower
      // than the slider's own 0.8s…5.3s base: at the top of that the ring crawled
      // across the board, while the fastest setting was already right. So the slider
      // index is remapped onto 0.8s…2.5s rather than used directly as a duration.
      (function () {
        const CROSS = 22;       // board width in --fx-x units → delay = dist * speed / CROSS
        const CROSS_MIN = 800;  // ms for one board-width at Speed 0, matching the board
        const CROSS_MAX = 2500; // …and at Speed 5
        const TRAIL = 0.6;      // a key's flash lasts this multiple of the crossing
        const RISE = 0.14;      // …of which this fraction is the rise; the rest is decay

        // A flash's pulse shape: where it peaks and where it is dark again, as fractions
        // of the flash's own duration, so a bar keeps its width at every speed.
        //
        // The default is a swell — quick rise, long decay — which is what makes a
        // travelling front drag a trail of fading keys behind it.
        const SWELL = [RISE, 1];
        // Launch has no trail: up fast, held, down fast. The light is simply on while the
        // front is crossing a key and gone once it has passed, rather than fading out over
        // most of a second the way Explode and Ripples do.
        const BLIP = [.25, .75];
        // How long Launch's bar stays lit, as a fraction of the crossing. A row is about
        // fifteen keys, so this keeps the front one or two keys wide at any speed.
        const LAUNCH_TRAIL = .14;

        // Glittering: gap between sparkles, and a sparkle's own length, at Speed 0…5.
        // The flash has to be long enough that its decay reads as a fade-out like the
        // other effects have — at 130ms it was a blink, and the board also felt frantic.
        const TICK_MIN = 90, TICK_MAX = 420;
        const FLASH_MIN = 380, FLASH_MAX = 900;
        const rnd = (a, b) => a + Math.random() * (b - a);

        // The key geometry never changes while the board is up, so cache the key
        // nodes and their coordinates instead of querying and parsing 104 style
        // attributes on every keypress.
        //
        // Only the .key nodes and x/y are cached — NOT the .glow/.underglow/.legend
        // children. Blazor re-renders (connecting, disconnecting, a remap) patch the
        // DOM and can swap those children while keeping the .key div, and animating a
        // detached child is silent: the rings get created, count 416, and never
        // paint. Children are read off k.children at press time instead.
        let cache = null, cacheLen = 0, cacheFirst = null;
        const keysOf = kb => {
          const keys = kb.querySelectorAll('.key');
          if (cache && cacheLen === keys.length && cacheFirst === keys[0] &&
              cacheFirst.isConnected) return cache;
          cache = Array.prototype.map.call(keys, k => ({
            k,
            x: parseFloat(k.style.getPropertyValue('--fx-x')) || 0,
            y: parseFloat(k.style.getPropertyValue('--fx-y')) || 0,
          }));
          cacheLen = keys.length; cacheFirst = keys[0];
          return cache;
        };

        // The slider position 0…5. --fx-step is the raw index; with no index (a
        // hand-set preview) it inverts the base formula. Note parseFloat on a CSS time
        // yields seconds while WAAPI wants milliseconds — reading it raw made every
        // ripple flash 0.48ms long.
        const stepIndex = kb => {
          const base = (parseFloat(kb.style.getPropertyValue('--fx-speed')) || 3) * 1000;
          const raw = kb.style.getPropertyValue('--fx-step');
          return Math.min(5, Math.max(0, raw === '' ? (base - 800) / 900 : parseFloat(raw)));
        };
        // Crossing time. Deliberately much narrower than the slider's own 0.8s…5.3s
        // base: at the top of that the ripple crawled across the board, while the
        // fastest setting was already right, so the index is remapped onto 0.8s…2.5s.
        const crossing = kb => CROSS_MIN + stepIndex(kb) * (CROSS_MAX - CROSS_MIN) / 5;

        // The four light layers a flash moves, indexed in the order used below:
        // bottom bleed, deck pool, cap halo, legend colour.
        const DARK = [0, 0, 0, 'var(--legend-unlit)'];
        const LIT = b => [b * .8, b * .9, 1, 'var(--legend-lit)'];
        const kf = (p, rest, peak, shape) => {
          const [rise, fall] = shape || SWELL;
          const kfs = [{ [p]: rest }, { [p]: peak, offset: rise }, { [p]: rest, offset: fall }];
          // A shape that ends before the end of the animation needs the dark value stated
          // again: without a keyframe at offset 1 Chrome fills one in from the element's
          // underlying style, which happens to match here but should not be relied on.
          if (fall < 1) kfs.push({ [p]: rest, offset: 1 });
          return kfs;
        };

        // Take one key from its resting light to the effect's light and back.
        // fill:none plus a final value equal to the resting one means there is no snap
        // for the layers' .08s transitions to animate.
        function flash(k, rest, peak, dur, extra, shape) {
          const opt = Object.assign({ duration: dur, easing: 'linear', fill: 'none' }, extra);
          // Home.razor emits every .key as glow, underglow, legend, halo in that order.
          const [glow, under, legend, halo] = k.children;
          glow.animate(kf('opacity', rest[0], peak[0], shape), opt);
          under.animate(kf('opacity', rest[1], peak[1], shape), opt);
          halo.animate(kf('opacity', rest[2], peak[2], shape), opt);
          // Colour cannot add — unlit ink plus a saturated hue clamps to white — so the
          // legend is always replaced, never composed.
          legend.animate(kf('color', rest[3], peak[3], shape), opt);
        }

        // Ripples: a ring leaves the pressed key. Every key gets its own animation,
        // delayed by its distance, so rings stack and their light adds up.
        function ripple(kb, k, speed, dur, bright) {
          const ox = parseFloat(k.style.getPropertyValue('--fx-x')) || 0;
          const oy = parseFloat(k.style.getPropertyValue('--fx-y')) || 0;
          const peak = LIT(bright);
          for (const L of keysOf(kb))
            flash(L.k, DARK, peak, dur,
                  { delay: Math.hypot(L.x - ox, L.y - oy) * speed / CROSS, composite: 'add' });
        }

        // Explode and Launch: light runs out of the pressed key to the left and right.
        // Explode keeps it to the row that was pressed — press T and Q W E R T Y U I O P
        // light while every other row stays dark. Launch does exactly the same on every row
        // at once, so the wavefront is a line running down the board's height.
        //
        // Both measure real pixel x (through sweepOf, the same cache Rolling uses) rather
        // than --fx-x. Ripples can live in that space because a ring forgives a distorted
        // coordinate; a front running to the edge cannot. --fx-x adds key widths and forgets
        // the gaps, so the same number sits in different physical places on rows with
        // different key counts, and the light would reach the end of one row before another.
        //
        // speed is already the time for one full board width, so normalised distance times
        // speed is the delay directly. What the two differ in is the pulse: Explode keeps
        // Ripples' swell, so each key fades back out over most of a second; Launch uses a
        // short blip, so the front is a hard line with nothing lit behind it.
        function spread(kb, k, speed, bright, o) {
          const pos = sweepOf(kb);
          const self = pos.find(e => e.k === k);
          if (!self) return;
          const peak = LIT(bright);
          for (const L of pos) {
            // Same row, decided by vertical overlap rather than by matching tops: a key
            // that spans two rows — the numpad Enter and +, the main block's backslash —
            // then lights both rows it covers, which is what pressing something that tall
            // should do.
            if (o.rowOnly && (L.bottom <= self.top || L.top >= self.bottom)) continue;
            flash(L.k, DARK, peak, o.dur,
                  { delay: Math.abs(L.p - self.p) * speed, composite: 'add' }, o.shape);
          }
        }

        // SingleOn / SingleOff: only the key that was pressed moves. Confirmed on the
        // board — SingleOn is a dark board where the pressed key lights and fades back
        // out; SingleOff is its inverse, a lit board where the pressed key dips to dark
        // and fades back up. Nothing stacks, so it replaces rather than adds.
        function single(kb, k, dur, bright, inverse) {
          const lit = LIT(bright);
          flash(k, inverse ? lit : DARK, inverse ? DARK : lit, dur);
        }

        // Glittering: a dark board where random keys flash at random moments on their
        // own — nothing is press-triggered. A CSS animation cannot do this: its delay is
        // fixed, so a field of them keeps the same beat forever and reads as a metronome
        // rather than a twinkle. One self-scheduling timer picks a key and reuses flash().
        //
        // Falling (rain / matrix): a stream runs down every column on the board in the
        // chosen colour, each at its own phase, on a dark board. Not a random selection of
        // columns — that left most of the board dark forever, because a column the random
        // draw never happened to pick simply never lit.
        //
        // The tail is never drawn — it falls out of the timing. Each step lights the head
        // key with a fade as long as TAIL steps, so the keys the head has already passed
        // are still glowing, each further into its fade than the one ahead of it. That is
        // also why the head reads brightest for free.
        // The rate is tuned against the real board: the first cut fell 1.2× too fast.
        // TAIL is in rows, so stretching the tick stretches the fade with it and the
        // trail keeps the same length in keys rather than in milliseconds. It has to stay
        // above 2: at 1.8 the fade dies before the head has moved two rows, so only the
        // key directly behind is lit and the stream reads as a single dot falling rather
        // than a head dragging a fading trail.
        const STEP_MIN = 96, STEP_MAX = 360;   // ms per row at Speed 0…5
        const TAIL = 4;                        // rows of trail behind the head
        const STAGGER = 4;                     // chains are split into this many groups

        // Columns, from real geometry rather than --fx-x: that property accumulates key
        // widths but not the gaps between them, so rows with different key counts (the
        // 20-key function row vs a 4-key numpad row) put the same number at different
        // physical places. getBoundingClientRect is exact, and it is read once per cache
        // rebuild, not per frame.
        //
        // A column is a chain: walking the rows top to bottom, each key joins the chain
        // whose lowest key sits nearest above it, or starts a chain of its own where the
        // row has a gap. Rows have different key widths, so a fixed x could not do this —
        // it would land in a different physical key each row and the rain would drift
        // sideways. Every key is assigned to exactly one chain, so every key rains.
        // Cached with the same staleness guard as keysOf, rebuilt if Blazor swaps keys.
        let colCache = null, colCacheFirst = null;
        function chainsOf(kb) {
          const keys = kb.querySelectorAll('.key');
          if (colCache && colCacheFirst === keys[0] && keys[0].isConnected) return colCache;
          const byTop = new Map();
          for (const k of keys) {
            const r = k.getBoundingClientRect();
            if (!r.width) continue;
            const top = Math.round(r.top / 4);      // same visual row → same bucket
            if (!byTop.has(top)) byTop.set(top, []);
            byTop.get(top).push({ k, cx: r.left + r.width / 2, w: r.width });
          }
          const rows = [...byTop.entries()].sort((a, b) => a[0] - b[0]).map(e =>
            e[1].sort((a, b) => a.cx - b.cx));
          // How far off-centre a key may be and still be the same column: a unit key and
          // a half. Derived from the measured median rather than a constant so it scales
          // with zoom, and tight enough that the numpad cannot adopt a stream from the
          // main block across the gap between them.
          const ws = rows.flat().map(e => e.w).sort((a, b) => a - b);
          const tol = ws.length ? ws[ws.length >> 1] * 1.5 : 60;

          const chains = [];
          let above = [];                            // chains whose lowest key is the row above
          for (const row of rows) {
            const next = [];
            for (const e of row) {
              let best = null, bestGap = Infinity;
              for (const c of above) {
                const gap = Math.abs(c.lastCx - e.cx);
                if (gap < bestGap) { best = c; bestGap = gap; }
              }
              const c = best && bestGap <= tol ? best : (chains.push({ keys: [] }), chains[chains.length - 1]);
              c.keys.push(e.k);
              c.lastCx = e.cx;
              next.push(c);
            }
            above = next;
          }
          colCache = chains; colCacheFirst = keys[0];
          return chains;
        }

        let fallOn = false, fallStreams = null, fallSrc = null, fallBin = 0;
        function fallTick() {
          const kb = document.getElementById('keyboard');
          if (!kb || !kb.classList.contains('fx-falling')) {
            fallOn = false; fallStreams = null; fallSrc = null; return;
          }
          const step = stepIndex(kb);
          const tick = STEP_MIN + step * (STEP_MAX - STEP_MIN) / 5;
          const bright = parseFloat(kb.style.getPropertyValue('--key-glow')) || 0;
          if (bright > 0) {
            const chains = chainsOf(kb);
            // chainsOf hands back the same array while its cache holds, so identity is the
            // signal that the board changed and the heads need scattering again.
            //
            // Each stream gets a random starting row and a random group. The group matters:
            // if every chain advanced on the same instant, every head on the board would
            // brighten together 12 times a second — a strobe with a glow around it rather
            // than rain. Split into groups advanced a fraction of a tick apart, the heads
            // are always at different points of their fade.
            if (fallSrc !== chains) {
              fallSrc = chains;
              fallStreams = chains.map(c => ({
                keys: c.keys,
                head: Math.floor(Math.random() * c.keys.length),
                group: Math.floor(Math.random() * STAGGER),
              }));
            }
            // TAIL is in rows, and the fade is what draws them: a key lit now is still
            // visibly glowing TAIL rows later, each one further into its fade. At 4 the three
            // rows behind the head sit near 0.88, 0.59 and 0.29 — that lights a lot of the
            // board, which is the price of a trail you can actually see, and the stagger keeps
            // it from pulsing. Below 2 the fade dies before the head has moved two rows and
            // each stream is a lone dot. Above 4 the tail is longer than the chains are tall,
            // so every column is lit top to bottom and the board stops reading as rain.
            const dur = tick * TAIL;
            for (const s of fallStreams) {
              if (s.group !== fallBin) continue;
              flash(s.keys[s.head], DARK, LIT(bright), dur);
              s.head = s.head + 1 >= s.keys.length ? 0 : s.head + 1;
            }
          }
          fallBin = (fallBin + 1) % STAGGER;
          setTimeout(fallTick, tick / STAGGER);
        }

        // Glittering's own state: a key that is still fading out must not be picked
        // again, so the draw is from the dark ones only. Without this the random pick
        // lands on a lit key and restarts its flash, which reads as stuttering rather
        // than twinkling.
        let glitterOn = false;
        const glitterBusy = new Set();
        function glitterTick() {
          const kb = document.getElementById('keyboard');
          if (!kb || !kb.classList.contains('fx-glitter')) { glitterOn = false; glitterBusy.clear(); return; }
          const step = stepIndex(kb);
          const dur = FLASH_MIN + step * (FLASH_MAX - FLASH_MIN) / 5;
          const bright = parseFloat(kb.style.getPropertyValue('--key-glow')) || 0;
          const idle = [...kb.querySelectorAll('.key')].filter(k => !glitterBusy.has(k));
          if (idle.length && bright > 0) {
            const k = idle[Math.floor(Math.random() * idle.length)];
            glitterBusy.add(k);
            setTimeout(() => glitterBusy.delete(k), dur);
            flash(k, DARK, LIT(bright), dur);
          }
          setTimeout(glitterTick, rnd(1, 2) * (TICK_MIN + step * (TICK_MAX - TICK_MIN) / 5));
        }

        // Colourful: every key cross-fades between random colours on its own schedule.
        // The colour picked in the UI is ignored — the board is confetti.
        //
        // Why this needs two colour tanks per key.
        //
        // Interpolating a colour is not a composited operation, so a key whose colour is
        // animating repaints every frame. On this board that costs 20.9ms a frame, and it
        // does not care how the value is produced: one animation on the key, four on the
        // leaf layers, a registered custom property shared by the layers, the same thing
        // through currentColor — all 20.9ms. Nor does it help to hold a steady colour
        // between fades: with only a quarter of the keys mid-fade it is still 20.9ms,
        // because Chrome invalidates any element with a running colour animation every
        // frame whether or not the value moved. Only steps() escapes that, and steps() is
        // exactly what made the fade look steppy.
        //
        // Opacity is composited — 416 opacity animations cost nothing — so the fade is
        // done in opacity instead. Each key has two colour tanks, the normal .glow and
        // .underglow and a second copy: one fades out while the other fades in, and each
        // tank changes hue with a single step at the exact moment it is fully transparent,
        // where the change cannot be seen. The colour a key shows therefore moves
        // continuously from hue to hue while nothing anywhere interpolates a colour.
        // Measured 4.2ms, the same as a still board.
        //
        // .halo and .legend are not worth a tank of their own. They step between the hues,
        // four times per cross-fade, tracking whichever tank is brighter.
        const FADE_MIN = 450, FADE_MAX = 1800;   // ms per colour-to-colour cross-fade
        const PAIRS = 12;                        // cross-fades per tank before hues repeat
        let colourOn = false, colourTune = '', colourAnims = [];
        // Full saturation at mid lightness. Pushed lighter and the extremes read as white
        // rather than as a colour, and the board stops looking random.
        const randColour = () => `hsl(${Math.floor(Math.random() * 360)} 100% 55%)`;
        const colourTuneOf = kb =>
          (FADE_MIN + stepIndex(kb) * (FADE_MAX - FADE_MIN) / 5) + '/' +
          (parseFloat(kb.style.getPropertyValue('--key-glow')) || 0).toFixed(2);
        function colourfulStop() {
          for (const a of colourAnims) a.cancel();
          colourAnims = []; colourOn = false; colourTune = '';
        }
        function colourfulStart(kb) {
          colourfulStop();
          const fade = FADE_MIN + stepIndex(kb) * (FADE_MAX - FADE_MIN) / 5;
          const bright = parseFloat(kb.style.getPropertyValue('--key-glow')) || 0;
          const P = fade * 2;                    // one tank's fade out and back again
          const cycle = P * PAIRS;
          const blur = (14 * bright).toFixed(1) + 'px';
          // The layers' own full opacity, matching app.css: .glow .8, .underglow .9.
          const gOp = bright * .8, uOp = bright * .9;
          // Phase is set by assigning currentTime after creating the animation, not with a
          // negative delay. Chrome ignores a negative delay on a steps()-eased infinite
          // animation: it reports the delay in getTiming() and a local time that accounts
          // for it, but computes progress 0 regardless, so every key sat on the first hue
          // of its palette and cross-faded the same two colours forever. linear respects
          // the same delay, which is why the opacity half looked right and hid the bug.
          //
          // The steps() easing goes on the animation, aligned to the keyframes, never on
          // each keyframe. Two reasons, both measured:
          //
          // steps(1) on the animation divides the whole timeline into one step, so it
          // samples offset 0 and holds it: currentTime advances, progress stays 0, and no
          // later keyframe is ever read.
          //
          // Per-keyframe steps() costs four times as much. A colour animation on text
          // (the legend) or on a blurred shadow (the halo) costs ~4ms a frame on this board
          // either way — the same at 24 or 48 steps, because Chrome re-resolves the value
          // every frame it cannot prove is unchanged. Step easing on the animation is a
          // frame-skip Chrome does apply, and with the steps aligned to the keyframes the
          // held value is identical.
          const stepped = (el, mk, cols, at) => {
            const a = el.animate(
              cols.map((c, j) => Object.assign(mk(c), { offset: j / (cols.length - 1) })),
              { duration: cycle, easing: `steps(${cols.length - 1}, jump-end)`,
                iterations: Infinity });
            a.currentTime = at;
            colourAnims.push(a);
          };
          const faded = (el, from, mid, at) => {
            const a = el.animate(
              [{ opacity: from }, { opacity: mid, offset: .5 }, { opacity: from }],
              { duration: P, easing: 'linear', iterations: Infinity });
            a.currentTime = at;
            colourAnims.push(a);
          };
          const mkC = c => ({ color: c }), mkB = c => ({ backgroundColor: c }),
                mkS = c => ({ boxShadow: `0 0 ${blur} ${c}` });
          for (const k of kb.querySelectorAll('.key')) {
            const [glow, under, legend, halo] = k.children;
            const [glowB, underB] = [...k.children].slice(4);
            // A chain of hues per key. A key is always cross-fading between two neighbours
            // in it, so no key shows the same hue twice in a row. Per key rather than one
            // shared chain: with 104 keys walking the same 24 hues the board settles into a
            // palette instead of looking random.
            const C = Array.from({ length: 2 * PAIRS }, randColour);
            // Tank A takes the even entries, tank B the odd, each closing on its own first
            // value so the loop is seamless.
            const alternating = skip => Array.from({ length: PAIRS + 1 },
              (_, j) => C[(2 * j + skip) % (2 * PAIRS)]);
            // What .legend and .halo should show. They get no tank of their own, so they
            // step — but they step four times per cross-fade, once per dominance quarter,
            // so each held value is the colour of whichever tank is brighter for that
            // quarter and a key's legend never sits on an unrelated hue.
            //
            // Within one cross-fade the key sweeps from one tank's hue to the other's, and
            // which tank is brighter flips at the quarter points, so two steps per fade
            // would still be wrong half the time. Tank A's clock is a fade behind tank B's,
            // which is why the even quarters name C[2m-2] rather than C[2m].
            const quarters = Array.from({ length: 4 * PAIRS + 1 }, (_, j) => {
              const m = Math.floor(j / 4), r = j % 4;
              const i = r === 0 ? 2 * m - 2 : r === 3 ? 2 * m : 2 * m + 1;
              return C[((i % (2 * PAIRS)) + 2 * PAIRS) % (2 * PAIRS)];
            });
            // One clock per key, started at a random point. The opacity pair reads it
            // directly; the colour animations are put fade earlier, because a tank has to
            // change hue at the moment it is transparent, and tank A is transparent at
            // tau = fade while tank B is transparent at tau = 0.
            const tau = cycle + Math.random() * cycle;
            faded(glow, gOp, 0, tau); faded(under, uOp, 0, tau);
            faded(glowB, 0, gOp, tau); faded(underB, 0, uOp, tau);
            stepped(glow, mkC, alternating(0), tau - fade);
            stepped(under, mkB, alternating(0), tau - fade);
            stepped(glowB, mkC, alternating(1), tau);
            stepped(underB, mkB, alternating(1), tau);
            stepped(legend, mkC, quarters, tau);
            stepped(halo, mkS, quarters, tau);
          }
          colourTune = colourTuneOf(kb);
          colourOn = true;
        }

        // Outward, Scrolling, Rolling and Rotating are the same thing seen from four angles:
        // one band of brightness travelling across the board, repeating, with Direction
        // reversing it. Outward sends it radially out from the middle, Scrolling drops it
        // from the top edge to the bottom, Rolling takes it from the left edge to the right,
        // and Rotating spins it around the middle like a searchlight. So the pulse lives here
        // once and each effect only supplies where its keys sit, how fast it goes, and how
        // much of the trip the band covers.
        //
        // Wave already does the linear case from the left edge with a CSS animation-delay
        // off --fx-x, and that trick stops working for anything but a horizontal sweep.
        // --fx-x accumulates key widths but not the gaps between them, so a 4-key numpad
        // row accumulates four widths while the 20-key row above it accumulates twenty: the
        // same number lands in the middle of the board and on the numpad at once, and a
        // tall Enter key sits on one row index while covering two. getBoundingClientRect is
        // exact, read once per cache rebuild rather than per frame.
        //
        // Three of the four layers animate opacity, which is composited and so costs nothing.
        // The legend animates its colour, which is not composited at all — that is what makes
        // Breath cost more than a band crossing the board, and it is unavoidable here: the
        // label has to fade to the theme's unlit ink, and no amount of opacity does that.
        const BAND_TOP = 0.18, BAND_END = 0.6;  // where a key peaks, and is dark again
        const OUT_PERIOD = 1.8, OUT_SPREAD = 0.85;   // centre to corner
        const SC_PERIOD = 1.4, SC_SPREAD = 0.8;      // top edge to bottom edge
        const RL_PERIOD = 1.4, RL_SPREAD = 0.8;      // left edge to right edge
        // One revolution per period, so spread is exactly 1: angle is cyclic, and a key at
        // 0.999 and one at 0.001 are neighbours on the board and neighbours in time, which is
        // what stops the spoke tearing where atan2 wraps. The pulse is deliberately lopsided
        // — up in 5% and down over 30% — because a sweeping beam has a sharp leading edge
        // and a tail, not a symmetric swell.
        const ROT_PERIOD = 1.4, ROT_SPREAD = 1;
        const ROT_TOP = 0.05, ROT_END = 0.35;
        // Flowing walks a line along one row, finishes it, and only then starts the row
        // below, so its cycle covers the whole board: six rows means six row-sweeps per
        // period. spread is 1 because the walk is cyclic — the last key of the bottom row is
        // followed by the first key of the top row. The pulse is deliberately far narrower
        // than a row's own slot (1/6 of the period): a key stays lit for about a fifth of
        // the time the front takes to cross its row, so the line is two or three keys wide
        // and the rest of the row is dark, rather than most of a row glowing at once.
        const FL_PERIOD = 2.4, FL_SPREAD = 1;
        const FL_TOP = 0.01, FL_END = 0.03;
        // Shuttle: every row runs its own line at the same time, and neighbouring rows run
        // them opposite ways — row 1 left to right, row 2 right to left, row 3 left to right.
        // Each line shuttles: it crosses its row, and comes back. It does not wrap, so the
        // cycle is the round trip and the crossing takes half of it.
        //
        // The pulse is a half-width either side of the key's own place in the row, so it is
        // wide enough that a row's keys are never all dark at once: the function row's keys sit
        // about 0.09 of a row apart, and a narrower band leaves gaps the line falls between.
        const SH_PERIOD = 1.0, SH_SPREAD = 1;
        const SH_TOP = 0.11, SH_END = 0.11;
        // Pulsating: a sine drawn across the board, scrolling sideways. The keys that are lit
        // at any instant are the ones the curve is passing over, so the picture is a line
        // winding up and down through the rows, and any single column sees its brightness
        // slide to the bottom row and back again — the pulse. The curve is sampled into the
        // keyframes rather than expressed as a delay: a delay can only say when a key lights,
        // not where the line is, and it is the line that is the effect.
        // One cycle of the wave, written as the chain of speed-ups applied to the original 1.4
        // so the next adjustment is a comparison rather than a guess at what the last number
        // was: 1.2×, then another 1.2×.
        const PU_PERIOD = 1.4 / 1.2 / 1.2;
        // Wave periods per half-board. u is distance from the middle, so it runs 0…1 twice
        // across the board: 1.5 here is about three periods from edge to edge.
        const PU_PERIODS = 1.5;
        // How thick the curve reads, in sine units, where the rows are spaced 2/(rows−1) = 0.4
        // apart on a six-row board. Below that spacing some columns have no key near enough to
        // the curve to light at all, and the line breaks into scattered dots; at 0.45 every
        // column has one bright key, and past about 0.6 the neighbouring rows start glowing
        // too, which makes it read as a band rather than a line.
        const PU_WIDTH = 0.6;
        // Keyframes used to draw one cycle. Shared by every effect sampled through
        // sampledPulse below, so it is not prefixed with either effect's name.
        const FX_SAMPLES = 32;
        // How long a key keeps fading after the curve has passed it, in cycles. The curve
        // crosses a given key about twice a cycle, so the trail has to run out inside the half
        // cycle before the next one arrives — past roughly 0.4 the board never goes dark again
        // and the whole thing reads as tinted rather than as a line moving over a dark board.
        // The decay drains linearly to nothing (see sampledPulse), so this is the trail's real
        // length, not a time constant that leaves a faint tail running on forever.
        const PU_FADE = 0.4;

        // Tilt: a bunch of backslashes. A '\' is exactly the set of keys sharing one value of
        // (y − x), so the effect lights bands of constant diagonal position and walks them
        // square to themselves. Nothing here curves — that is what separates it from
        // Pulsating's sine, which is why it gets its own light function and shares only the
        // sampling.
        const TI_GAP = 3;         // how far apart the slashes stand, in key widths
        const TI_WIDTH = 0.35;    // how thick each one reads, as a fraction of that gap
        const TI_TRAVEL = 2;      // slashes crossed per cycle; whole, so the loop closes
        // One cycle, written as the speed-up applied to the original 1.4 so the next
        // adjustment is a comparison rather than a guess at what the last number was.
        const TI_PERIOD = 1.4 / 1.2;
        // How long a slash keeps fading after its front has gone, in cycles. Two slashes cross
        // per cycle, so any one point is re-lit every half cycle, and the slash's own width
        // eats into that: 0.30 is the longest trail that still lets every key reach black
        // (measured — the worst key floors at 0.009). At 0.32 the worst key never drops below
        // 0.047 and the board reads as tinted between the lines rather than dark. A longer
        // tail is only available by making the lines thinner, i.e. trading TI_WIDTH for it.
        const TI_FADE = 0.30;
        // The pulse has to be narrower than the period it repeats in. Wave's is a
        // full-period swell, which reads well sweeping one axis; spread across a board it
        // means every key is always mid-swell, and the band wraps into a second, dimmer one
        // travelling the other way. Holding the rest level from `end` to the end of the
        // period leaves a dark gap for the band to travel through.
        const travelPulse = (kb, anims, pos, { period, spread, top = BAND_TOP, end = BAND_END,
                                               dirInPos = false, bounce = false }) => {
          // --fx-speed is a CSS time, so parseFloat hands back seconds; WAAPI wants ms.
          // Scaling the period rather than the spread slows the band without widening it:
          // the pulse is a fraction of the same period, so it travels the extra time at the
          // extra speed and covers the same ground.
          const T = (parseFloat(kb.style.getPropertyValue('--fx-speed')) || 3) * 1000 * period;
          const bright = parseFloat(kb.style.getPropertyValue('--key-glow')) || 0;
          // Flowing reverses only the horizontal part — Direction sends the walk right to
          // left, but still top row to bottom row — so it folds that into the position
          // itself. Negating p here would flip the row order too.
          const dir = dirInPos ? 1 : (kb.classList.contains('fx-rev') ? -1 : 1);
          for (const { k, p } of pos) {
            // A bouncing band cannot be staggered the way every other traveller is.
            // Alternation mirrors the whole pass about its end, so shifting a key's start time
            // moves its outward and return peaks by the same amount: the line goes out in the
            // right order but comes back in the right order too, and the two cross over. So
            // for a bounce the spike sits at the key's own place in the row instead, and the
            // mirror puts the return on the far side of the pattern — out at p, back at 2 − p.
            const q = bounce ? (dir > 0 ? p : 1 - p) : top;
            const rise = bounce ? Math.max(0, q - top) : 0;
            const back = bounce ? Math.min(1, q + end) : end;
            // The sign looks backwards and is not. A key's local time is its currentTime
            // plus elapsed wall time, so the key with the SMALLER currentTime is the one
            // that reaches its peak later. Growing the offset with position therefore sent
            // the ring inward; measuring peak time against real distance is what caught it.
            // A bouncing band needs no offset at all — its pattern starts with the band at
            // the near end — but never a negative one: an infinite animation sitting below
            // zero is in its before-phase and paints nothing.
            const at = bounce ? 0 : T - dir * p * T * spread;
            const pulse = (el, prop, lo, hi) => {
              const a = el.animate([{ [prop]: lo }, { [prop]: lo, offset: rise },
                                    { [prop]: hi, offset: q }, { [prop]: lo, offset: back },
                                    { [prop]: lo, offset: 1 }],
                // This easing belongs to the whole animation, so it warps every pass: keyframe
                // offsets stop being proportional to time and the band would crawl through the
                // middle and sprint at the ends. A travelling band wants constant speed, and
                // its shape is already in the keyframes. The others keep the soft ease because
                // their stagger is what carries the motion, not the keyframe positions.
                { duration: T, easing: bounce ? 'linear' : 'ease-in-out', iterations: Infinity,
                  direction: bounce ? 'alternate' : 'normal' });
              a.currentTime = at;
              anims.push(a);
            };
            // Off means off. These are the same DARK and LIT the press effects use, so a key
            // the band has left looks exactly like an unlit key rather than a dim version of
            // the chosen colour — a band that only ever moved between two lit levels left the
            // whole board tinted in the selection, which is not what the board does.
            //
            // The legend moves its colour, not its opacity: fading opacity sinks the label
            // into the cap instead of turning the backlight off behind it, and the board would
            // lose its labels between bands. Colour cannot be composed, only replaced.
            const [glow, under, legend, halo] = k.children, lit = LIT(bright);
            pulse(glow, 'opacity', DARK[0], lit[0]);
            pulse(under, 'opacity', DARK[1], lit[1]);
            pulse(halo, 'opacity', DARK[2], lit[2]);
            pulse(legend, 'color', DARK[3], lit[3]);
          }
        };
        // Speed, Brightness, Direction and board width: everything the animations were
        // built from, so a change here means they have to be rebuilt.
        const travelTune = kb => kb.style.getPropertyValue('--fx-speed') + '/' +
          (parseFloat(kb.style.getPropertyValue('--key-glow')) || 0).toFixed(2) + '/' +
          (kb.classList.contains('fx-rev') ? 'rev' : 'fwd') + '/' +
          Math.round(kb.getBoundingClientRect().width);

        let outOn = false, outTune = '', outAnims = [];
        let ringCache = null, ringCacheFirst = null, ringCacheW = 0;
        // Distance from the board's centre, normalised so the farthest key is 1.
        function ringOf(kb) {
          const keys = kb.querySelectorAll('.key');
          const box = kb.getBoundingClientRect();
          if (ringCache && ringCacheFirst === keys[0] && keys[0].isConnected &&
              ringCacheW === box.width) return ringCache;
          const cx = box.left + box.width / 2, cy = box.top + box.height / 2;
          const raw = [];
          let max = 0;
          for (const k of keys) {
            const r = k.getBoundingClientRect();
            if (!r.width) continue;
            const d = Math.hypot(r.left + r.width / 2 - cx, r.top + r.height / 2 - cy);
            if (d > max) max = d;
            raw.push([k, d]);
          }
          ringCache = raw.map(([k, d]) => ({ k, p: max ? d / max : 0 }));
          ringCacheFirst = keys[0]; ringCacheW = box.width;
          return ringCache;
        }
        function outwardStop() {
          for (const a of outAnims) a.cancel();
          outAnims = []; outOn = false; outTune = '';
        }
        function outwardStart(kb) {
          outwardStop();
          travelPulse(kb, outAnims, ringOf(kb), { period: OUT_PERIOD, spread: OUT_SPREAD });
          outTune = travelTune(kb);
          outOn = true;
        }

        let scOn = false, scTune = '', scAnims = [];
        let bandCache = null, bandCacheFirst = null, bandCacheW = 0;
        // How far down the board a key sits, 0 at the top row and 1 at the bottom, from
        // the measured top of the highest key to the bottom of the lowest. Measured rather
        // than taken from --fx-y because the numpad's Enter and + and the main block's \
        // span two rows: a row index would put one of those bands in the wrong place.
        function bandOf(kb) {
          const keys = kb.querySelectorAll('.key');
          const box = kb.getBoundingClientRect();
          if (bandCache && bandCacheFirst === keys[0] && keys[0].isConnected &&
              bandCacheW === box.width) return bandCache;
          const mid = [];
          let lo = Infinity, hi = -Infinity;
          for (const k of keys) {
            const r = k.getBoundingClientRect();
            if (!r.width) continue;
            mid.push([k, (r.top + r.bottom) / 2]);
            if (r.top < lo) lo = r.top;
            if (r.bottom > hi) hi = r.bottom;
          }
          bandCache = mid.map(([k, cy]) => ({ k, p: hi > lo ? (cy - lo) / (hi - lo) : 0 }));
          bandCacheFirst = keys[0]; bandCacheW = box.width;
          return bandCache;
        }
        function scrollStop() {
          for (const a of scAnims) a.cancel();
          scAnims = []; scOn = false; scTune = '';
        }
        function scrollStart(kb) {
          scrollStop();
          // No fx-rev means top to bottom, which is what the keyboard does by default;
          // reversing the offsets makes the band climb.
          travelPulse(kb, scAnims, bandOf(kb), { period: SC_PERIOD, spread: SC_SPREAD });
          scTune = travelTune(kb);
          scOn = true;
        }

        let rlOn = false, rlTune = '', rlAnims = [];
        let sweepCache = null, sweepCacheFirst = null, sweepCacheW = 0;
        // How far across the board a key sits, 0 at the left edge and 1 at the right, from
        // the measured left of the leftmost key to the right of the rightmost. Not --fx-x,
        // which is the thing that cannot be used for this: it adds key widths and forgets
        // the gaps, so the numpad's keys come out with the same number as keys sitting in
        // the middle of the main block, and the band would reach them half a board early.
        function sweepOf(kb) {
          const keys = kb.querySelectorAll('.key');
          const box = kb.getBoundingClientRect();
          if (sweepCache && sweepCacheFirst === keys[0] && keys[0].isConnected &&
              sweepCacheW === box.width) return sweepCache;
          const mid = [];
          let lo = Infinity, hi = -Infinity;
          for (const k of keys) {
            const r = k.getBoundingClientRect();
            if (!r.width) continue;
            mid.push([k, (r.left + r.right) / 2, r.top, r.bottom]);
            if (r.left < lo) lo = r.left;
            if (r.right > hi) hi = r.right;
          }
          // top and bottom ride along because Explode needs to know which row a key is in,
          // and a fourth cache of the same measurements would only be a chance for the two
          // to disagree.
          sweepCache = mid.map(([k, cx, top, bottom]) => ({
            k, p: hi > lo ? (cx - lo) / (hi - lo) : 0, top, bottom,
          }));
          sweepCacheFirst = keys[0]; sweepCacheW = box.width;
          return sweepCache;
        }
        function rollingStop() {
          for (const a of rlAnims) a.cancel();
          rlAnims = []; rlOn = false; rlTune = '';
        }
        function rollingStart(kb) {
          rollingStop();
          travelPulse(kb, rlAnims, sweepOf(kb), { period: RL_PERIOD, spread: RL_SPREAD });
          rlTune = travelTune(kb);
          rlOn = true;
        }

        let rotOn = false, rotTune = '', rotAnims = [];
        let spinCache = null, spinCacheFirst = null, spinCacheW = 0;
        // Where a key sits around the board's centre, as a fraction of a full turn. The
        // centre of a 96% board is roughly under G/H/B, so those keys take their angle from
        // which side of that point they are on rather than how far: they light when the
        // spoke points at them, which is what a beam sweeping out of the middle does.
        function spinOf(kb) {
          const keys = kb.querySelectorAll('.key');
          const box = kb.getBoundingClientRect();
          if (spinCache && spinCacheFirst === keys[0] && keys[0].isConnected &&
              spinCacheW === box.width) return spinCache;
          const cx = box.left + box.width / 2, cy = box.top + box.height / 2;
          const out = [];
          for (const k of keys) {
            const r = k.getBoundingClientRect();
            if (!r.width) continue;
            // Screen y grows downward, so atan2 grows clockwise rather than the way a
            // mathematician draws it. Left as clockwise: that is the direction the default
            // setting spins, and Direction flips it from there.
            const a = Math.atan2(r.top + r.height / 2 - cy, r.left + r.width / 2 - cx);
            out.push({ k, p: (a + Math.PI) / (2 * Math.PI) });
          }
          spinCache = out; spinCacheFirst = keys[0]; spinCacheW = box.width;
          return spinCache;
        }
        function rotatingStop() {
          for (const a of rotAnims) a.cancel();
          rotAnims = []; rotOn = false; rotTune = '';
        }
        function rotatingStart(kb) {
          rotatingStop();
          travelPulse(kb, rotAnims, spinOf(kb),
            { period: ROT_PERIOD, spread: ROT_SPREAD, top: ROT_TOP, end: ROT_END });
          rotTune = travelTune(kb);
          rotOn = true;
        }

        let flOn = false, flTune = '', flAnims = [];
        let bandRows = null, bandRowsFirst = null, bandRowsW = 0;
        // The board's keys grouped into rows. A row is a run of keys starting within half a
        // key of the first one: keys in a row share their top exactly and rows sit a few
        // pixels apart, so half a key bridges a row without merging two. Grouped by measured
        // top rather than --fx-y's row index because the numpad's Enter and + and the main
        // block's \ are two rows tall, and the row they start in is the only one that is not
        // a guess.
        //
        // Shared because Flowing walks these rows and Pulsating slants across them: two
        // separate groupings would be free to disagree about where a row boundary is, and the
        // two effects would then not agree about which row a key belongs to either.
        function rowBands(kb) {
          const keys = kb.querySelectorAll('.key');
          const box = kb.getBoundingClientRect();
          if (bandRows && bandRowsFirst === keys[0] && keys[0].isConnected &&
              bandRowsW === box.width) return bandRows;
          const meas = [];
          let minH = Infinity;
          for (const k of keys) {
            const r = k.getBoundingClientRect();
            if (!r.width) continue;
            meas.push({ k, top: r.top, cx: r.left + r.width / 2 });
            if (r.height < minH) minH = r.height;
          }
          meas.sort((a, b) => a.top - b.top);
          const rows = [];
          for (const m of meas) {
            const row = rows[rows.length - 1];
            if (row && m.top - row.top <= minH / 2) row.keys.push(m);
            else rows.push({ top: m.top, keys: [m] });
          }
          bandRows = rows; bandRowsFirst = keys[0]; bandRowsW = box.width;
          return bandRows;
        }

        let rowCache = null, rowCacheSrc = null, rowCacheRev = false;
        // Where a key sits in the order the walk visits them, 0 at the left end of the top
        // row and 1 at the right end of the bottom one: the row index plus the key's place
        // along that row, over the number of rows. A pulse moving through that space crosses
        // one row, finishes it, and only then starts the next — which is the whole difference
        // between Flowing and Scrolling's band down the middle of the board.
        //
        // x is normalised within its own row, so every row takes the same time to cross
        // whatever it holds — the function row's light simply moves a little faster per
        // millimetre than the numpad's does.
        function rowsOf(kb) {
          const rows = rowBands(kb);
          const rev = kb.classList.contains('fx-rev');
          if (rowCache && rowCacheSrc === rows && rowCacheRev === rev) return rowCache;
          const out = [];
          rows.forEach((row, n) => {
            let lo = Infinity, hi = -Infinity;
            for (const m of row.keys) {
              if (m.cx < lo) lo = m.cx;
              if (m.cx > hi) hi = m.cx;
            }
            for (const m of row.keys) {
              const along = hi > lo ? (m.cx - lo) / (hi - lo) : 0;
              out.push({ k: m.k, p: (n + (rev ? 1 - along : along)) / rows.length });
            }
          });
          rowCache = out; rowCacheSrc = rows; rowCacheRev = rev;
          return rowCache;
        }
        function flowingStop() {
          for (const a of flAnims) a.cancel();
          flAnims = []; flOn = false; flTune = '';
        }
        function flowingStart(kb) {
          flowingStop();
          travelPulse(kb, flAnims, rowsOf(kb),
            { period: FL_PERIOD, spread: FL_SPREAD, top: FL_TOP, end: FL_END, dirInPos: true });
          flTune = travelTune(kb);
          flOn = true;
        }

        let shOn = false, shTune = '', shAnims = [];
        let shutCache = null, shutCacheSrc = null;
        // Where a key sits along its own row, 0 at one end and 1 at the other, with alternate
        // rows measured from the opposite end. That mirror is the entire effect: one shared
        // pulse walking through these positions sends row 1 left to right and row 2 right to
        // left at the same moment, and keeps the two exactly mirrored — when row 1's line is a
        // third of the way across, row 2's is two thirds.
        //
        // The board-wide direction is deliberately left out of it, unlike Flowing, which folds
        // it in: here travelPulse still owns it, so Direction flips every row at once instead
        // of only the horizontal part.
        function shuttleOf(kb) {
          const rows = rowBands(kb);
          if (shutCache && shutCacheSrc === rows) return shutCache;
          const out = [];
          rows.forEach((row, n) => {
            let lo = Infinity, hi = -Infinity;
            for (const m of row.keys) {
              if (m.cx < lo) lo = m.cx;
              if (m.cx > hi) hi = m.cx;
            }
            for (const m of row.keys) {
              const along = hi > lo ? (m.cx - lo) / (hi - lo) : 0;
              out.push({ k: m.k, p: n % 2 ? 1 - along : along });
            }
          });
          shutCache = out; shutCacheSrc = rows;
          return shutCache;
        }
        function shuttleStop() {
          for (const a of shAnims) a.cancel();
          shAnims = []; shOn = false; shTune = '';
        }
        function shuttleStart(kb) {
          shuttleStop();
          travelPulse(kb, shAnims, shuttleOf(kb),
            { period: SH_PERIOD, spread: SH_SPREAD, top: SH_TOP, end: SH_END, bounce: true });
          shTune = travelTune(kb);
          shOn = true;
        }

        let puOn = false, puTune = '', puAnims = [];
        let waveCache = null, waveCacheFirst = null, waveCacheW = 0;
        // Where a key sits relative to the curve: u is how far it is from the middle line, 0
        // in the centre and 1 at either edge, and v is how far down, −1 at the top row and 1
        // at the bottom. Distance rather than place is what makes the wave leave the middle
        // and run out both ways: the two halves share a phase at the centre, so the curve is
        // continuous there and mirrors outward. A key lights when the curve reaches its row at
        // its distance — which is what makes the lit keys form a line rather than a band.
        function waveOf(kb) {
          const keys = kb.querySelectorAll('.key');
          const box = kb.getBoundingClientRect();
          if (waveCache && waveCacheFirst === keys[0] && keys[0].isConnected &&
              waveCacheW === box.width) return waveCache;
          const raw = [];
          let lo = Infinity, hi = -Infinity, top = Infinity, bottom = -Infinity;
          for (const k of keys) {
            const r = k.getBoundingClientRect();
            if (!r.width) continue;
            raw.push([k, r.left + r.width / 2, r.top + r.height / 2]);
            if (r.left < lo) lo = r.left;
            if (r.right > hi) hi = r.right;
            if (r.top < top) top = r.top;
            if (r.bottom > bottom) bottom = r.bottom;
          }
          const midY = (top + bottom) / 2, halfY = (bottom - top) / 2;
          const midX = (lo + hi) / 2, halfX = (hi - lo) / 2;
          waveCache = raw.map(([k, cx, cy]) => ({
            k,
            u: halfX ? Math.abs(cx - midX) / halfX : 0,
            v: halfY ? (cy - midY) / halfY : 0,
          }));
          waveCacheFirst = keys[0]; waveCacheW = box.width;
          return waveCache;
        }
        // Draw the curve by sampling it. Each key gets one animation whose keyframes are that
        // key's own brightness over one cycle: how far the curve is from the key at each
        // moment, turned into light. Sampling is what makes this different from every other
        // traveller — they stagger identical keyframes with currentTime, which can say when a
        // key lights but not where the line is, and here the line is the whole effect.
        // Shared by the two effects that draw a picture rather than send a band: sample a
        // light function over one cycle, push it through the leaky decay, and hand the result
        // to the four layers as keyframes. `light` says how lit a key is at a point in the
        // cycle, in whatever coordinates that effect works in.
        //
        // Sampling finer than the keyframes keeps the fade smooth rather than a staircase, and
        // the cycles thrown away beforehand let the decay settle, so the loop joins up with no
        // jump where it restarts.
        function sampledPulse(kb, anims, pos, light, period, fade) {
          const T = (parseFloat(kb.style.getPropertyValue('--fx-speed')) || 3) * 1000 * period;
          const bright = parseFloat(kb.style.getPropertyValue('--key-glow')) || 0;
          const SUB = 4, PRE = 3;
          const steps = FX_SAMPLES * SUB;
          // The trail has to actually end. A pure exponential never reaches zero, so where the
          // picture repeats inside one cycle — Tilt sends two slashes past a key — the last
          // one's trail is still up when the next arrives, no matter how small the time
          // constant, and the board never goes dark. That reads as the whole board tinted in
          // the chosen colour rather than as lines moving over a dark board. Draining a fixed
          // amount per step runs the light out in exactly `fade` cycles, so the trail can stay
          // long and the gaps still go black.
          const drain = 1 / (steps * fade);
          for (const e of pos) {
            const prof = new Array(FX_SAMPLES + 1);
            let b = 0;
            for (let c = -PRE; c < 1; c++)
              for (let s = 0; s < steps; s++) {
                const t = c + s / steps;
                b = Math.max(light(e, t), b - drain);
                if (c === 0 && s % SUB === 0) prof[s / SUB] = b;
              }
            // One cycle on is the same as the start, by construction.
            prof[FX_SAMPLES] = prof[0];
            // The profile is 0 at rest and 1 at full light, so each layer's own value is
            // simply its share of LIT. Rest is DARK — nothing at all — for the same reason
            // travelPulse gives it: a key the curve has left must look like an unlit key, not
            // like the chosen colour turned down.
            const frames = (prop, at) =>
              prof.map((x, s) => ({ [prop]: at(x), offset: s / FX_SAMPLES }));
            const add = (el, prop, at) =>
              anims.push(el.animate(frames(prop, at),
                { duration: T, easing: 'linear', iterations: Infinity }));
            const [glow, under, legend, halo] = e.k.children, lit = LIT(bright);
            add(glow, 'opacity', x => lit[0] * x);
            add(under, 'opacity', x => lit[1] * x);
            add(halo, 'opacity', x => lit[2] * x);
            // The legend's light is a colour, so the profile says how far the mix has travelled
            // toward the lit hue instead of scaling a number. Colour cannot be composed, only
            // replaced, and fading the element's opacity would sink the label into the cap
            // rather than turn the backlight off behind it.
            add(legend, 'color', x => `color-mix(in srgb, var(--legend-lit) ${Math.round(x * 100)}%,` +
              ` var(--legend-unlit))`);
          }
        }

        function wavePulse(kb, anims, pos) {
          // Reversing sends the curve inward from the edges instead of outward from the
          // middle. The sine itself is left alone, so the curve keeps its shape.
          const dir = kb.classList.contains('fx-rev') ? -1 : 1;
          sampledPulse(kb, anims, pos,
            (e, t) => {
              const off = Math.sin(2 * Math.PI * (dir * e.u * PU_PERIODS - t)) - e.v;
              return Math.max(0, 1 - Math.abs(off) / PU_WIDTH);
            }, PU_PERIOD, PU_FADE);
        }
        function pulsatingStop() {
          for (const a of puAnims) a.cancel();
          puAnims = []; puOn = false; puTune = '';
        }
        function pulsatingStart(kb) {
          pulsatingStop();
          wavePulse(kb, puAnims, waveOf(kb));
          puTune = travelTune(kb);
          puOn = true;
        }

        let tiOn = false, tiTune = '', tiAnims = [];
        let tiltCache = null, tiltCacheFirst = null, tiltCacheW = 0;
        // Where a key stands along the diagonal, in slash widths: w is its perpendicular
        // distance from the top-left-most key, counted in slashes, so a key is on a slash
        // whenever w is near a whole number. The distance is divided by the narrowest key on
        // the board — the board's own 1u unit — so the slashes stay the same size in keys
        // however the window is resized, and dividing by √2 makes it square to the line rather
        // than measured along it, which would space the slashes √2 too far apart.
        function tiltOf(kb) {
          const keys = kb.querySelectorAll('.key');
          const box = kb.getBoundingClientRect();
          if (tiltCache && tiltCacheFirst === keys[0] && keys[0].isConnected &&
              tiltCacheW === box.width) return tiltCache;
          const raw = [];
          let unit = Infinity, lo = Infinity;
          for (const k of keys) {
            const r = k.getBoundingClientRect();
            if (!r.width) continue;
            const d = (r.top + r.height / 2) - (r.left + r.width / 2);
            raw.push([k, d]);
            if (r.width < unit) unit = r.width;
            if (d < lo) lo = d;
          }
          tiltCache = raw.map(([k, d]) =>
            ({ k, w: unit > 0 ? (d - lo) / (unit * Math.SQRT2 * TI_GAP) : 0 }));
          tiltCacheFirst = keys[0]; tiltCacheW = box.width;
          return tiltCache;
        }
        function tiltPulse(kb, anims, pos) {
          // The front is wherever x is a whole number, so adding the travel to w walks it
          // toward smaller values: up and to the right, which is how the board runs it.
          // Reversing subtracts instead and sends the slashes down and to the left. The travel
          // is a whole number of slashes per cycle either way, so the pattern at the end of a
          // cycle is the pattern at its start and the loop never jumps.
          const dir = kb.classList.contains('fx-rev') ? -1 : 1;
          sampledPulse(kb, anims, pos,
            (e, t) => {
              const x = e.w + dir * t * TI_TRAVEL;
              return Math.max(0, 1 - Math.abs(x - Math.round(x)) / TI_WIDTH);
            }, TI_PERIOD, TI_FADE);
        }
        function tiltStop() {
          for (const a of tiAnims) a.cancel();
          tiAnims = []; tiOn = false; tiTune = '';
        }
        function tiltStart(kb) {
          tiltStop();
          tiltPulse(kb, tiAnims, tiltOf(kb));
          tiTune = travelTune(kb);
          tiOn = true;
        }

        // Glittering, Falling, Colourful and the six travellers all run on their own, and
        // the effect is chosen by Blazor writing a class — there is no event for that, so a
        // slow watchdog starts them. Each chain stops itself the moment its class is gone,
        // so an unselected effect costs nothing.
        setInterval(() => {
          const kb = document.getElementById('keyboard');
          if (!kb) return;
          if (!glitterOn && kb.classList.contains('fx-glitter')) { glitterOn = true; glitterTick(); }
          if (!fallOn && kb.classList.contains('fx-falling')) { fallOn = true; fallTick(); }
          if (kb.classList.contains('fx-colourful')) {
            // Colourful has no loop of its own, so this is the only thing that notices the
            // sliders: the animations repeat forever and were built for the old values.
            if (!colourOn) colourfulStart(kb);
            else if (colourTuneOf(kb) !== colourTune) colourfulStart(kb);
          } else if (colourOn) colourfulStop();
          if (kb.classList.contains('fx-outward')) {
            if (!outOn) outwardStart(kb);
            else if (travelTune(kb) !== outTune) outwardStart(kb);
          } else if (outOn) outwardStop();
          if (kb.classList.contains('fx-scrolling')) {
            if (!scOn) scrollStart(kb);
            else if (travelTune(kb) !== scTune) scrollStart(kb);
          } else if (scOn) scrollStop();
          if (kb.classList.contains('fx-rolling')) {
            if (!rlOn) rollingStart(kb);
            else if (travelTune(kb) !== rlTune) rollingStart(kb);
          } else if (rlOn) rollingStop();
          if (kb.classList.contains('fx-rotating')) {
            if (!rotOn) rotatingStart(kb);
            else if (travelTune(kb) !== rotTune) rotatingStart(kb);
          } else if (rotOn) rotatingStop();
          if (kb.classList.contains('fx-flowing')) {
            if (!flOn) flowingStart(kb);
            else if (travelTune(kb) !== flTune) flowingStart(kb);
          } else if (flOn) flowingStop();
          if (kb.classList.contains('fx-pulsating')) {
            if (!puOn) pulsatingStart(kb);
            else if (travelTune(kb) !== puTune) pulsatingStart(kb);
          } else if (puOn) pulsatingStop();
          if (kb.classList.contains('fx-tilt')) {
            if (!tiOn) tiltStart(kb);
            else if (travelTune(kb) !== tiTune) tiltStart(kb);
          } else if (tiOn) tiltStop();
          if (kb.classList.contains('fx-shuttle')) {
            if (!shOn) shuttleStart(kb);
            else if (travelTune(kb) !== shTune) shuttleStart(kb);
          } else if (shOn) shuttleStop();
        }, 500);

        window.DotJazzPress = function (k) {
          const kb = document.getElementById('keyboard');
          if (!kb || !k.animate) return;
          const cls = kb.classList;
          const isRipple = cls.contains('fx-ripple');
          const isExplode = cls.contains('fx-explode');
          const isLaunch = cls.contains('fx-launch');
          const isOn = cls.contains('fx-single-on');
          const isOff = cls.contains('fx-single-off');
          if (!isRipple && !isExplode && !isLaunch && !isOn && !isOff) return;
          const speed = crossing(kb);
          const dur = speed * TRAIL;
          const bright = parseFloat(kb.style.getPropertyValue('--key-glow')) || 0;
          if (isRipple) ripple(kb, k, speed, dur, bright);
          else if (isExplode) spread(kb, k, speed, bright, { rowOnly: true, dur });
          else if (isLaunch) spread(kb, k, speed, bright,
                                     { dur: speed * LAUNCH_TRAIL, shape: BLIP });
          else single(kb, k, dur, bright, isOff);
        };
      })();
