      // Hover tooltip for the keyboard AND mouse previews: one floating
      // element on <body>, shown 500ms after entering any [data-tip] and
      // hidden immediately on leave. Delegated, so no per-element listeners
      // and no Blazor round-trips.
      (function () {
        let tip = null, timer = 0, cur = null;
        const hide = () => { clearTimeout(timer); cur = null; if (tip) tip.classList.remove('show'); };
        document.addEventListener('mouseover', e => {
          const k = e.target.closest && e.target.closest('[data-tip]');
          if (k === cur) return;
          clearTimeout(timer);
          if (!k) { if (tip) tip.classList.remove('show'); cur = null; return; }
          cur = k;
          timer = setTimeout(() => {
            if (!tip) { tip = document.createElement('div'); tip.className = 'key-tip'; document.body.appendChild(tip); }
            tip.textContent = k.getAttribute('data-tip');
            tip.classList.add('show');
            const r = k.getBoundingClientRect();
            let x = r.left + r.width / 2 - tip.offsetWidth / 2;
            let y = r.top - tip.offsetHeight - 7;
            if (y < 4) y = r.bottom + 7;   // top row: flip below the cap
            x = Math.max(4, Math.min(x, innerWidth - tip.offsetWidth - 4));
            tip.style.left = x + 'px';
            tip.style.top = y + 'px';
          }, 500);
        });
        document.addEventListener('mouseout', e => {
          const k = e.target.closest && e.target.closest('[data-tip]');
          if (k && k === cur && !k.contains(e.relatedTarget)) hide();
        });
      })();
