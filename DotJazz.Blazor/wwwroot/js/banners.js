
      // Relocate the banners into the keyboard stage once Blazor renders it
      // (#compat-slot in Home.razor). Until then they sit as a full-width
      // bar at the top of the page, so the warning is visible even while
      // the WASM runtime downloads. Moving a DOM node keeps its listeners.
      (function () {
        const banners = ['compat-browser', 'compat-linux']
          .map(id => document.getElementById(id)).filter(Boolean);
        const move = () => {
          const slot = document.getElementById('compat-slot');
          if (!slot) return false;
          banners.forEach(b => slot.appendChild(b));
          return true;
        };
        if (move()) return;
        const obs = new MutationObserver(() => { if (move()) obs.disconnect(); });
        obs.observe(document.body, { childList: true, subtree: true });
      })();

      // Copy button for the banner's udev rule.
      (function () {
        const btn = document.getElementById('compat-copy');
        if (!btn) return;
        btn.addEventListener('click', async () => {
          await DotJazzCompat.copy(document.querySelector('#compat-linux pre').textContent);
          btn.textContent = 'Copied ✓';
          setTimeout(() => { btn.textContent = 'Copy'; }, 1500);
        });
      })();
