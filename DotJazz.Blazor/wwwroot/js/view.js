
      // Right click on the bare pond = feeding (DotJazzBg.feed). The context
      // menu is suppressed there — there is nothing on the water to copy, and
      // the gesture is too good to share. Everywhere else, and in the other
      // backdrops, the browser menu stays exactly where it was.
      (function () {
        const background = n => document.documentElement.classList.contains('zen')
          // Zen: the UI is gone, so every point is the pond — except the eye
          // button itself (clicks there belong to Blazor, not the fish).
          ? !(n.closest && n.closest('.zen-btn'))
          : (n === document.body || (n.classList &&
            (n.classList.contains('stage') || n.classList.contains('workspace'))));
        document.addEventListener('contextmenu', e => {
          if (!background(e.target)) return;
          if (window.DotJazzBg && DotJazzBg.feed(e.clientX, e.clientY)) e.preventDefault();
        });
        // View chrome: Blazor pushes the two html classes through this API
        // (boot script applies them pre-paint from the same settings blob).
        window.DotJazzView = {
          set: function (crt, zen, auto) {
            const c = document.documentElement.classList;
            c.toggle('crt', !!crt); c.toggle('zen', !!zen); c.toggle('zen-auto', !!auto);
          }
        };
        // Idle watcher — Blazor arms it (DotNetObjectReference) only while a
        // koi pond is showing. One countdown at a time: activity resets it,
        // and when it finally runs out the .NET side slides the UI into zen.
        // The NEXT activity wakes it back (OnWake) — but a click on the zen
        // button itself must not wake, or the button's own ToggleZen would
        // blink the UI back into hiding (wake + toggle = double flip).
        (function () {
          let ref = null, timer = 0, fired = false;
          const MS = 60000;
          function kick() { fired = true; if (ref) ref.invokeMethodAsync('OnIdle').catch(function () {}); }
          function bump(ev) {
            if (fired && ev && ev.target && ev.target.closest && ev.target.closest('.zen-btn')) return;
            if (fired) { fired = false; if (ref) ref.invokeMethodAsync('OnWake').catch(function () {}); }
            if (ref) { clearTimeout(timer); timer = setTimeout(kick, MS); }
          }
          ['mousemove', 'mousedown', 'keydown', 'wheel', 'touchstart'].forEach(function (ev) {
            document.addEventListener(ev, bump, { passive: true });
          });
          window.DotJazzView.setIdle = function (dotnetRef, enabled) {
            clearTimeout(timer);
            ref = enabled ? dotnetRef : null;
            fired = false;
            if (ref) timer = setTimeout(kick, MS);
          };
        })();
        // Esc brings the interface back from zen. No Blazor circuit needed
        // for the listener; the click just drives the (Blazor-rendered)
        // eye button so state and persistence stay on the C# side.
        document.addEventListener('keydown', e => {
          if (e.key === 'Escape' && document.documentElement.classList.contains('zen') &&
              !document.documentElement.classList.contains('zen-auto')) {
            const b = document.querySelector('.zen-btn');
            if (b) { e.preventDefault(); b.click(); }
          }
        });
      })();
