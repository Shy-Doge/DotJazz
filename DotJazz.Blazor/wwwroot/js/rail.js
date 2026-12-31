

      // Sidebar rail: drag-to-resize + collapse, all client-side so Blazor
      // never round-trips for it. Width and collapsed state live in
      // localStorage and are applied immediately (before first render, so
      // there is no 340px flash). Events are delegated: the grip/toggle are
      // Blazor-rendered static markup that appears long after this script.
      (function () {
        const W = 'ajazz.rail.w', C = 'ajazz.rail.collapsed';
        const DEF = 340, MIN = 300;
        let w = Math.max(MIN, +localStorage.getItem(W) || DEF);
        const maxW = () => Math.min(720, window.innerWidth - 420);
        const apply = () =>
          document.documentElement.style.setProperty('--rail-w', Math.min(w, maxW()) + 'px');
        if (localStorage.getItem(C) === '1') document.body.classList.add('rail-collapsed');
        apply();
        window.addEventListener('resize', apply);

        let drag = null;
        document.addEventListener('pointerdown', e => {
          const g = e.target.closest('.rail-grip');
          if (!g) return;
          drag = { sx: e.clientX, sw: w };
          document.body.classList.add('rail-drag');
          try { g.setPointerCapture(e.pointerId); } catch { }
          e.preventDefault();
        });
        document.addEventListener('pointermove', e => {
          if (!drag) return;
          w = Math.max(MIN, Math.min(drag.sw - (e.clientX - drag.sx), maxW()));
          apply();
        });
        document.addEventListener('pointerup', () => {
          if (!drag) return;
          drag = null;
          document.body.classList.remove('rail-drag');
          localStorage.setItem(W, w);
        });
        document.addEventListener('dblclick', e => {
          if (!e.target.closest('.rail-grip')) return;   // double-click: default width
          w = DEF; apply(); localStorage.setItem(W, w);
        });
        document.addEventListener('click', e => {
          if (!e.target.closest('.rail-toggle')) return;
          const c = document.body.classList.toggle('rail-collapsed');
          localStorage.setItem(C, c ? '1' : '0');
        });
      })();
