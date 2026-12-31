      // Accessibility helpers used by Blazor components via JS interop.
      window.DotJazzA11y = {
        // Dialog focus management: focus the panel on open (so Escape and
        // typing land inside the dialog) and keep Tab / Shift+Tab cycling
        // through the dialog's own focusable elements — without it focus
        // escapes behind the overlay onto the page the user can no longer
        // see. Returns a handle whose dispose() uninstalls the listener;
        // Modal disposes it on teardown.
        trapFocus(panel) {
          const sel = 'a[href],button:not([disabled]),input:not([disabled]),' +
                      'select:not([disabled]),textarea:not([disabled]),[tabindex]:not([tabindex="-1"])';
          const focusables = () => [...panel.querySelectorAll(sel)]
            .filter(el => el.offsetWidth || el.offsetHeight || el === document.activeElement);
          panel.focus();
          const onKey = e => {
            if (e.key !== 'Tab') return;
            const items = focusables();
            if (!items.length) { e.preventDefault(); return; }
            const first = items[0], last = items[items.length - 1];
            const active = document.activeElement;
            if (e.shiftKey && (active === first || active === panel)) { e.preventDefault(); last.focus(); }
            else if (!e.shiftKey && active === last) { e.preventDefault(); first.focus(); }
          };
          panel.addEventListener('keydown', onKey);
          return { dispose() { panel.removeEventListener('keydown', onKey); } };
        },

        // Bring a keyboard-highlighted list option into view inside its
        // scrolling container (Dropdown uses it while arrowing through a
        // long effect list). Takes the option's element id.
        scrollIntoView(id) {
          const el = typeof id === 'string' ? document.getElementById(id) : id;
          if (el) el.scrollIntoView({ block: 'nearest' });
        },
      };
