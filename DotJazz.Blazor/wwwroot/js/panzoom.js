      // Pan and zoom for the keyboard preview: drag anywhere that isn't a key to move
      // the board, wheel to zoom, double-click the deck to fit it again, plus a small
      // control in the stage's corner.
      //
      // Zoom is CSS `zoom`, not a scale transform. The key glows are blurred
      // box-shadows and a transform resamples them, so zoomed in a 14px blur becomes a
      // smeared bitmap instead of a crisp 28px blur; zoom reflows, so every radius,
      // font and border is drawn at the size it ends up on screen. It also keeps the
      // effects honest for free: travelTune() hashes the board's measured width, so a
      // zoom invalidates and rebuilds every traveller — and each of them measures
      // positions as a ratio of the board or of the narrowest key, so the uniform
      // scale cancels out and an effect looks identical at any zoom.
      //
      // Panning is a transform, not scrollLeft, for the reason recorded on .stage: a
      // flex-centred child gets almost no scroll range and its left overflow cannot be
      // scrolled to at all. A translate also works when the board fits, which a scroll
      // never could.
      //
      // Both are written to .deck, which Blazor renders without a style attribute, so
      // re-renders leave the view alone. #keyboard inside it is the opposite case —
      // Blazor rewrites that element's style on every render, so nothing here touches
      // it.
      (function () {
        const MIN = 0.35, MAX = 4, PAD = 40, KEEP = 120;
        // Pan is kept in screen pixels and divided by the zoom when written, because
        // Chrome scales an element's own transform by its zoom. apx/apy are what is
        // actually on the element right now, which is what the clamp needs: tx/ty move
        // ahead of the element between a pointermove and the write.
        let z = 1, tx = 0, ty = 0, apx = 0, apy = 0;
        let touched = false, suppress = false, drag = null, editing = false, panRaf = 0;
        let tPan = null;
        // Touch pan/pinch only replaces the browser's gestures at phone width,
        // where the CSS pins the stage and takes touch-action with it; wider
        // touchscreens keep whatever the browser was already doing.
        const phoneMode = matchMedia('(max-width: 700px)');

        const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));
        const stageOf = n => n && n.closest ? n.closest('.stage') : null;
        const deckOf = stage => stage.querySelector('.deck');
        // A press that starts on one of these belongs to that thing, not to a pan.
        const pannable = e => !e.target.closest('.key, .m-hit, .dpi-strip, .view-ctrl, .build-tag, .compat-banner');

        function apply(stage) {
          const deck = deckOf(stage);
          if (!deck) return;
          deck.style.zoom = z;
          deck.style.setProperty('--pan-x', (tx / z).toFixed(2) + 'px');
          deck.style.setProperty('--pan-y', (ty / z).toFixed(2) + 'px');
          apx = tx; apy = ty;
          // Skipped while the readout is open as a field — a wheel notch during a
          // typing pause would otherwise wipe what the user has written.
          const label = editing ? null : document.getElementById('view-zoom');
          if (label) label.textContent = Math.round(z * 100) + '%';
        }

        // Free pan, but never free enough to lose the board: KEEP of it always stays
        // inside the stage on each axis, so a wild drag recovers on its own and the
        // reset is a convenience rather than an escape hatch. The bounds are measured
        // while the element still carries apx/apy, to undo them and find where the
        // deck would sit unpanned — measured rather than computed, since the flex
        // centring, the stage padding and the zoom all feed into that origin.
        //
        // Measured once per gesture (drag start, zoom, fit) and never inside the
        // pointermove handler: the move has already dirtied the deck's style writing
        // the pan offsets, and a geometry read right after that forces the browser to
        // recalculate the whole animated board — ~9ms per event, which backs the
        // pointer queue up into visible rubber-band lag.
        function panBounds(stage, deck) {
          const r = deck.getBoundingClientRect(), s = stage.getBoundingClientRect();
          const l = r.left - apx, t = r.top - apy;
          return { xn: s.left + KEEP - l - r.width, xx: s.right - KEEP - l,
                   yn: s.top + KEEP - t - r.height, yx: s.bottom - KEEP - t };
        }

        function clampPan(b) {
          tx = clamp(tx, b.xn, b.xx);
          ty = clamp(ty, b.yn, b.yx);
        }

        function setZoom(stage, next, cx, cy) {
          const deck = deckOf(stage);
          next = clamp(next, MIN, MAX);
          if (!deck || next === z) return;
          // Pin whatever is under the cursor: note what fraction of the deck it sits
          // on, zoom, then pan so that fraction lands back under it. Without this the
          // board always grows away from its own centre, which makes zooming into the
          // numpad a matter of luck.
          const r0 = deck.getBoundingClientRect();
          const fx = cx === undefined ? null : (cx - r0.left) / r0.width;
          const fy = cy === undefined ? null : (cy - r0.top) / r0.height;
          z = next;
          apply(stage);
          if (fx !== null) {
            const r1 = deck.getBoundingClientRect();
            tx += cx - fx * r1.width - r1.left;
            ty += cy - fy * r1.height - r1.top;
            clampPan(panBounds(stage, deck));
            apply(stage);
          }
          if (drag) drag.bounds = panBounds(stage, deck);   // mid-drag pinch/zoom
          if (tPan) tPan.bounds = panBounds(stage, deck);   // mid-gesture pinch
        }

        function fit(stage) {
          const deck = deckOf(stage);
          if (!deck || !deck.offsetWidth) return;
          const cs = getComputedStyle(stage);
          // offsetWidth stays the deck's own unzoomed box under zoom (measured), so it
          // is the right denominator whatever z currently is. Capped at 1: fitting a
          // board that already fits should never magnify it.
          const w = stage.clientWidth - parseFloat(cs.paddingLeft) - parseFloat(cs.paddingRight);
          const h = stage.clientHeight - parseFloat(cs.paddingTop) - parseFloat(cs.paddingBottom);
          z = clamp(Math.min((w - PAD) / deck.offsetWidth,
                             (h - PAD) / deck.offsetHeight, 1), MIN, MAX);
          tx = ty = 0;
          apply(stage);
        }

        function onWheel(e) {
          if (e.target.closest && e.target.closest('.view-ctrl')) return;
          // The stage does not scroll, so the wheel has nothing else to mean over it.
          e.preventDefault();
          let d = e.deltaY;
          if (e.deltaMode === 1) d *= 16;                       // line units
          else if (e.deltaMode === 2) d *= stage.clientHeight;  // pages
          touched = true;
          // Exponential, so a notch always means the same ratio rather than the same
          // number of pixels — the same step at 40% as at 400%. Trackpad pinch arrives
          // as a ctrlKey wheel with small deltas and needs no special case.
          setZoom(stage, z * Math.exp(-d * 0.0015), e.clientX, e.clientY);
        }

        document.addEventListener('pointerdown', e => {
          // Touch is left to the browser: it has its own two-finger pan and pinch, and
          // a drag handler layered on top would move the board twice.
          if (e.pointerType === 'touch' || e.button !== 0) return;
          const stage = stageOf(e.target);
          if (!stage || !pannable(e)) return;
          drag = { id: e.pointerId, x: e.clientX, y: e.clientY, moved: 0, stage,
                   bounds: panBounds(stage, deckOf(stage)) };
          try { stage.setPointerCapture(e.pointerId); } catch (err) { /* already held */ }
        });

        document.addEventListener('pointermove', e => {
          if (!drag || e.pointerId !== drag.id) return;
          const dx = e.clientX - drag.x, dy = e.clientY - drag.y;
          if (!dx && !dy) return;
          drag.x = e.clientX; drag.y = e.clientY;
          drag.moved += Math.abs(dx) + Math.abs(dy);
          if (drag.moved > 4) { drag.stage.classList.add('panning'); touched = true; }
          // Arithmetic and a style write only — no geometry reads (see panBounds).
          // Chrome coalesces moves to roughly one per frame already; the rAF gate is
          // there so the offsets land exactly once per composited frame.
          tx += dx; ty += dy;
          clampPan(drag.bounds);
          const st = drag.stage;
          if (!panRaf) panRaf = requestAnimationFrame(() => { panRaf = 0; apply(st); });
        });

        const endDrag = e => {
          if (!drag || e.pointerId !== drag.id) return;
          const stage = drag.stage;
          // A drag that actually moved must not also be a click: releasing over a key
          // would otherwise remap it. Also cleared on a timer, because a drag that ends
          // outside the window produces no click at all and the flag must not survive
          // to eat the user's next real one.
          if (drag.moved > 4) suppress = true;
          drag = null;
          stage.classList.remove('panning');
          setTimeout(() => { suppress = false; }, 0);
        };
        document.addEventListener('pointerup', endDrag);
        document.addEventListener('pointercancel', endDrag);

        // Phone: two fingers on the stage pan and pinch the board itself.
        // Below 700px the stage wears touch-action:none, so these pointers
        // arrive unmoved by the browser; one finger stays the browser's, so
        // taps still pick keys and the page still scrolls everywhere else.
        const touchPts = new Map();

        document.addEventListener('pointerdown', e => {
          if (e.pointerType !== 'touch' || !phoneMode.matches) return;
          const st = stageOf(e.target);
          if (!st) return;
          touchPts.set(e.pointerId, { x: e.clientX, y: e.clientY });
          if (touchPts.size === 2) {
            const [a, b] = [...touchPts.values()];
            tPan = { stage: st, bounds: panBounds(st, deckOf(st)), moved: 0,
                     mid: { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 },
                     dist: Math.hypot(a.x - b.x, a.y - b.y) };
          }
        });

        document.addEventListener('pointermove', e => {
          if (e.pointerType !== 'touch') return;
          const p = touchPts.get(e.pointerId);
          if (!p) return;
          p.x = e.clientX; p.y = e.clientY;
          if (!tPan || touchPts.size < 2) return;
          const [a, b] = [...touchPts.values()];
          const mid = { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 };
          const dist = Math.hypot(a.x - b.x, a.y - b.y);
          tPan.moved += Math.abs(mid.x - tPan.mid.x) + Math.abs(mid.y - tPan.mid.y);
          // Pinch first: setZoom anchors the point under the fingers and
          // re-clamps at the new scale; then the mid-point drag pans.
          if (dist > 8 && tPan.dist > 8)
            setZoom(tPan.stage, z * dist / tPan.dist, mid.x, mid.y);
          tx += mid.x - tPan.mid.x; ty += mid.y - tPan.mid.y;
          clampPan(tPan.bounds);
          const st = tPan.stage;
          if (!panRaf) panRaf = requestAnimationFrame(() => { panRaf = 0; apply(st); });
          tPan.mid = mid; tPan.dist = dist;
        });

        const endTouch = e => {
          if (e.pointerType !== 'touch') return;
          touchPts.delete(e.pointerId);
          if (!tPan || touchPts.size >= 2) return;
          // A gesture that moved must not also click, same as the mouse.
          if (tPan.moved > 4) { suppress = true; setTimeout(() => { suppress = false; }, 0); }
          tPan = null;
        };
        document.addEventListener('pointerup', endTouch);
        document.addEventListener('pointercancel', endTouch);

        // Capture phase, so this runs before Blazor's own document-level click handler.
        // Immediate, not plain stopPropagation: stopPropagation still lets listeners
        // bound to this same node run in the bubble phase, and the background ripple is
        // one — a pan that ended on the stage would otherwise also ring it.
        document.addEventListener('click', e => {
          if (!suppress) return;
          suppress = false;
          e.stopImmediatePropagation();
          e.preventDefault();
        }, true);

        // Double-click the readout to type an exact value. Enter or a click away
        // commits, Escape abandons, and anything unparseable just puts the old number
        // back — a field that can be left in a state the board is not in would be worse
        // than no field at all.
        function editZoom() {
          const label = document.getElementById('view-zoom');
          if (!label || editing) return;
          editing = true;
          label.textContent = '';
          const input = document.createElement('input');
          input.type = 'text';
          input.value = Math.round(z * 100) + '%';
          input.setAttribute('aria-label', 'Zoom percentage');
          label.appendChild(input);
          input.focus();
          input.select();
          const finish = commit => {
            if (!editing) return;      // Enter also triggers the blur; once is enough
            editing = false;
            // parseFloat stops at the '%', so "150", "150%" and " 150 % " all read.
            const v = commit ? parseFloat(input.value) : NaN;
            input.remove();
            if (Number.isFinite(v)) setZoom(stage, clamp(v / 100, MIN, MAX));
            apply(stage);              // re-states the readout either way
          };
          input.addEventListener('keydown', e => {
            if (e.key === 'Enter') finish(true);
            else if (e.key === 'Escape') finish(false);
            e.stopPropagation();
          });
          input.addEventListener('blur', () => finish(true));
        }

        document.addEventListener('dblclick', e => {
          if (e.target.closest && e.target.closest('.view-zoom')) { editZoom(); return; }
          const stage = stageOf(e.target);
          if (stage && pannable(e)) { touched = false; fit(stage); }
        });

        document.addEventListener('click', e => {
          const b = e.target.closest && e.target.closest('.view-ctrl [data-view]');
          if (!b) return;
          const stage = stageOf(b);
          if (!stage) return;
          if (b.dataset.view === 'fit') { touched = false; fit(stage); }
          else if (b.dataset.view === 'center') { tx = ty = 0; apply(stage); }
          else setZoom(stage, z * (b.dataset.view === 'in' ? 1.25 : 0.8));
        });

        // The stage only exists once Blazor has rendered, so wait for it rather than
        // assume it is there at load. The wheel listener goes on the stage and not on
        // document: a non-passive wheel listener makes Chrome wait for the main thread
        // before it will scroll anything under the pointer, and the sidebar really does
        // scroll — it would have paid for a gesture that only the canvas answers to.
        let stage = null;
        const boot = setInterval(() => {
          stage = document.querySelector('.stage');
          if (!stage || !stage.querySelector('.deck')) return;
          clearInterval(boot);
          stage.addEventListener('wheel', onWheel, { passive: false });
          fit(stage);
          addEventListener('resize', () => { if (!touched) fit(stage); });
        }, 200);
      })();
