      // Direct DOM theme updates for the color picker drag — avoids a full
      // Blazor re-render per input event. Home.razor renders #theme-vars with
      // the same content, so a later render simply re-states these values.
      window.DotJazzTheme = {
        setLight: function (on) {
          document.documentElement.classList.toggle('light', !!on);
        },
        apply: function (steel, steelDim, keyColor, glowColor, hexLabel) {
          // Edit the existing text node in place rather than replacing it.
          // #theme-vars / #hex-label are rendered by Blazor from a single
          // expression each, so their only child is the text node Blazor
          // tracks; setting textContent= would drop that node and every
          // later Blazor render would update the orphaned copy, leaving the
          // page stuck on the last dragged colour. nodeValue keeps the
          // reference valid AND fires the #theme-vars MutationObserver that
          // drives the favicon.
          setText(document.getElementById('theme-vars'),
            ':root{ --steel:' + steel + '; --steel-dim:' + steelDim + '; --accent:' + steel + '; }');
          var kb = document.getElementById('keyboard');
          if (kb) { kb.style.setProperty('--key-color', keyColor); kb.style.setProperty('--key-glow-color', glowColor); }
          setText(document.getElementById('hex-label'), hexLabel);
        }
      };
      function setText(el, text) {
        if (!el) return;
        // Blazor wraps a dynamic expression in marker comments, so the real
        // text node is usually the only TEXT child between comment nodes.
        // Update it in place (keeping Blazor's reference valid); only if the
        // shape is unexpected do we rebuild, which Blazor resyncs next render.
        var t = null, found = false;
        for (var c = el.firstChild; c; c = c.nextSibling) {
          if (c.nodeType === 3) { if (found) { el.textContent = text; return; } t = c; found = true; }
        }
        if (found) t.nodeValue = text; else el.textContent = text;
      }

      // The tab icon follows the accent, the way the header mark and the :root
      // variables already do.
      //
      // There is no CSS route to a favicon: an SVG used as an icon is its own document
      // and cannot see the page's custom properties, so the colours are baked into a
      // data URI and the <link> is swapped.
      //
      // The trigger is a MutationObserver on #theme-vars rather than a call from C#,
      // because that element is written from two places — Home.razor renders it, and
      // DotJazzTheme.apply rewrites it during a colour drag — and watching the value
      // means neither can forget the icon. It also means the icon cannot disagree with
      // the rest of the page, since it reads the same variable they do.
      (function () {
        const link = document.querySelector('link[rel="icon"]');
        if (!link) return;
        const parse = h => {
          const m = /^#?([\da-f]{2})([\da-f]{2})([\da-f]{2})$/i.exec((h || '').trim());
          return m ? [parseInt(m[1], 16), parseInt(m[2], 16), parseInt(m[3], 16)] : null;
        };
        const rgb = c => '#' + c.map(v => Math.round(v).toString(16).padStart(2, '0')).join('');
        // The three colours favicon.svg uses for brand red, restated as blends of it so
        // any accent keeps the same relationship: full strength at the top-left, 41% at
        // the bottom-right, and a stripe pale enough to read as a highlight rather than
        // as a second colour. Brand red reproduces the shipped file to within a unit.
        const paint = c => ({ top: rgb(c), deep: rgb(c.map(v => v * 0.41)),
                              stripe: rgb(c.map(v => v + (255 - v) * 0.53)) });
        let last = '';
        function sync(accent) {
          const p = paint(parse(accent) || [225, 6, 0]);
          last = accent;
          link.href = 'data:image/svg+xml,' + encodeURIComponent(
            '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64">' +
            '<defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="1">' +
            '<stop offset="0" stop-color="' + p.top + '"/>' +
            '<stop offset="1" stop-color="' + p.deep + '"/>' +
            '</linearGradient></defs>' +
            '<rect width="64" height="64" rx="14" fill="url(#g)"/>' +
            '<g fill="' + p.stripe + '" opacity=".85">' +
            '<rect x="17" y="17" width="4" height="30" rx="2"/>' +
            '<rect x="27" y="17" width="4" height="30" rx="2"/>' +
            '<rect x="37" y="17" width="4" height="30" rx="2"/>' +
            '<rect x="47" y="17" width="4" height="30" rx="2"/></g></svg>');
        }
        const read = () => getComputedStyle(document.documentElement)
          .getPropertyValue('--steel').trim();
        const boot = setInterval(() => {
          const el = document.getElementById('theme-vars');
          if (!el) {
            // Nothing to observe yet, but the pre-paint style in <head> already knows the
            // accent, so take it rather than shipping a brand-red icon for a second.
            const v = read();
            if (v && v !== last) sync(v);
            return;                            // Blazor has not rendered yet
          }
          clearInterval(boot);
          const first = read();
          if (first !== last) sync(first);
          new MutationObserver(() => {
            const v = read();
            if (v !== last) sync(v);
          }).observe(el, { childList: true, characterData: true, subtree: true });
        }, 200);
      })();
