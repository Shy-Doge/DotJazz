
      // A ring of the selected colour spreads out from a click on the background, under
      // the .bg-fx mask so only the "+" marks carry it.
      //
      // Only the bare background surfaces answer to it. Everything else on screen is a
      // thing with its own reaction to being clicked, and the deck belongs to the pan.
      // The view script's capture-phase suppression already swallows the click that ends
      // a drag, so panning never rings either.
      (function () {
        const host = document.querySelector('.bg-fx');
        if (!host) return;
        const background = n => document.documentElement.classList.contains('zen')
          // Zen: the UI is gone, so every point is the pond — except the eye
          // button itself (clicks there belong to Blazor, not the fish).
          ? !(n.closest && n.closest('.zen-btn'))
          : (n === document.body || (n.classList &&
            (n.classList.contains('stage') || n.classList.contains('workspace'))));
        document.addEventListener('click', e => {
          if (!background(e.target)) return;
          // In koi/off mode the pond swallows the click (its own ripple), or the
          // backdrop is bare and there is nothing to mask a ring onto anyway.
          if (window.DotJazzBg && DotJazzBg.click(e.clientX, e.clientY)) return;
          // .bg-fx is fixed at the viewport origin, so client coordinates are already
          // its own — no scroll or offset to account for.
          const spawn = cls => {
            const el = document.createElement('div');
            el.className = cls;
            el.style.left = e.clientX + 'px';
            el.style.top = e.clientY + 'px';
            el.addEventListener('animationend', () => el.remove());
            host.appendChild(el);
          };
          spawn('bg-dot');    // marks the spot
          spawn('bg-ring');   // and leaves it
        });
      })();
