
      // Browser/OS compatibility warnings (markup above). Runs at parse
      // time, before Blazor boots. Ground truth for WebHID is
      // `'hid' in navigator` — the UA string is only used to NAME the
      // browser in the message and to detect Linux (no UA equivalent).
      // init() is exposed so tests can drive it with fake inputs;
      // getState() feeds the settings modal, which re-shows dismissed
      // warnings (localStorage is the single source of truth).
      window.DotJazzCompat = {
        nameOf: function (ua) {
          return /Edg\//.test(ua) ? 'Microsoft Edge' :
                 /OPR\//.test(ua) ? 'Opera' :
                 /Firefox\//.test(ua) ? 'Firefox' :
                 /Chrome\//.test(ua) ? 'Chrome' :
                 /Safari\//.test(ua) ? 'Safari' : 'This browser';
        },
        isLinux: function (ua) { return /Linux|X11/.test(ua) && !/Android/.test(ua); },
        readDismissed: function () {
          try { return JSON.parse(localStorage.getItem('dotjazz.compat.dismissed') || '{}'); }
          catch (e) { return {}; }
        },
        init: function (ua, hasHid) {
          ua = ua || navigator.userAgent;
          if (hasHid === undefined) hasHid = 'hid' in navigator;
          const perm = this.readDismissed();
          const closed = {};   // ✕ = hide until reload; mute = localStorage
          const show = (id, key) => {
            const el = document.getElementById(id);
            if (!el || perm[key] || closed[key]) return;
            el.hidden = false;
            el.querySelector('.compat-close').addEventListener('click', () => {
              closed[key] = true;
              el.hidden = true;
            });
            el.querySelector('.compat-mute').addEventListener('click', () => {
              perm[key] = true;
              try { localStorage.setItem('dotjazz.compat.dismissed', JSON.stringify(perm)); } catch (e) { }
              el.hidden = true;
            });
          };
          if (!hasHid) {
            document.getElementById('compat-browser-name').textContent = this.nameOf(ua);
            show('compat-browser', 'browser');
          }
          if (this.isLinux(ua)) show('compat-linux', 'linux');
        },
        getState: function () {
          const d = this.readDismissed();
          // For the settings modal, "dismissed" = the banner is not on screen
          // right now — covers both ✕ (session) and Don't-show-again (perm).
          const off = id => { const el = document.getElementById(id); return !el || el.hidden; };
          return {
            webhid: 'hid' in navigator,
            linux: this.isLinux(navigator.userAgent),
            browser: this.nameOf(navigator.userAgent),
            dismissedBrowser: off('compat-browser'),
            dismissedLinux: off('compat-linux'),
          };
        },
        // Async clipboard with the classic hidden-textarea fallback.
        copy: async function (text) {
          try {
            await navigator.clipboard.writeText(text);
          } catch (e) {
            const ta = document.createElement('textarea');
            ta.value = text;
            ta.style.position = 'fixed'; ta.style.opacity = '0';
            document.body.appendChild(ta);
            ta.select();
            try { document.execCommand('copy'); } catch (e2) { }
            ta.remove();
          }
        },
      };
      DotJazzCompat.init();
