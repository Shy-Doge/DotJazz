
      // Click press animation: pointerdown depresses the preview key under
      // the cursor; the release is held ~110ms past pointerup so a quick
      // click still reads as a press, and pointerleave covers dragging off
      // the key while held. Uses .click-pressed so it never clears the
      // physical .pressed state from WebHid.startKeyTap.
      (function () {
        let held = null, timer = 0;
        const press = k => { clearTimeout(timer); if (held && held !== k) held.classList.remove('click-pressed'); held = k; k.classList.add('click-pressed'); DotJazzPress(k); };
        const release = () => {
          if (!held) return;
          const k = held; held = null;
          timer = setTimeout(() => k.classList.remove('click-pressed'), 110);
        };
        document.addEventListener('pointerdown', e => {
          const k = e.target.closest && e.target.closest('.key');
          if (k) press(k); else release();
        });
        document.addEventListener('pointerup', release);
        document.addEventListener('pointercancel', release);
      })();
