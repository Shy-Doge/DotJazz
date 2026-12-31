      (function () {
        const KEYS = {"AltLeft":[0,4],"AltRight":[0,64],"Apps":[1,101],"ArrowDown":[1,81],"ArrowLeft":[1,80],"ArrowRight":[1,79],"ArrowUp":[1,82],"Backquote":[1,53],"Backslash":[1,49],"Backslash2":[1,50],"Backspace":[1,42],"BracketLeft":[1,47],"BracketRight":[1,48],"CapsLock":[1,57],"Comma":[1,54],"ContextMenu":[7,1],"ControlLeft":[0,1],"ControlRight":[0,16],"Convert":[1,138],"Delete":[1,76],"Digit0":[1,39],"Digit1":[1,30],"Digit2":[1,31],"Digit3":[1,32],"Digit4":[1,33],"Digit5":[1,34],"Digit6":[1,35],"Digit7":[1,36],"Digit8":[1,37],"Digit9":[1,38],"End":[1,77],"Enter":[1,40],"Equal":[1,46],"Escape":[1,41],"F1":[1,58],"F10":[1,67],"F11":[1,68],"F12":[1,69],"F2":[1,59],"F3":[1,60],"F4":[1,61],"F5":[1,62],"F6":[1,63],"F7":[1,64],"F8":[1,65],"F9":[1,66],"Hangul":[1,144],"HangulHanja":[1,145],"Home":[1,74],"Insert":[1,73],"IntlBackslash":[1,100],"IntlRo":[1,135],"IntlYen":[1,137],"K107":[1,133],"KanaMode":[1,136],"KeyA":[1,4],"KeyB":[1,5],"KeyC":[1,6],"KeyD":[1,7],"KeyE":[1,8],"KeyF":[1,9],"KeyG":[1,10],"KeyH":[1,11],"KeyI":[1,12],"KeyJ":[1,13],"KeyK":[1,14],"KeyL":[1,15],"KeyM":[1,16],"KeyN":[1,17],"KeyO":[1,18],"KeyP":[1,19],"KeyQ":[1,20],"KeyR":[1,21],"KeyS":[1,22],"KeyT":[1,23],"KeyU":[1,24],"KeyV":[1,25],"KeyW":[1,26],"KeyX":[1,27],"KeyY":[1,28],"KeyZ":[1,29],"MetaLeft":[0,8],"MetaRight":[0,128],"Minus":[1,45],"NonConvert":[1,139],"NumLock":[1,83],"Numpad0":[1,98],"Numpad1":[1,89],"Numpad2":[1,90],"Numpad3":[1,91],"Numpad4":[1,92],"Numpad5":[1,93],"Numpad6":[1,94],"Numpad7":[1,95],"Numpad8":[1,96],"Numpad9":[1,97],"NumpadAdd":[1,87],"NumpadDecimal":[1,99],"NumpadDivide":[1,84],"NumpadEnter":[1,88],"NumpadMultiply":[1,85],"NumpadSubtract":[1,86],"PageDown":[1,78],"PageUp":[1,75],"Pause":[1,72],"Period":[1,55],"PrintScreen":[1,70],"Quote":[1,52],"ScrollLock":[1,71],"Semicolon":[1,51],"ShiftLeft":[0,2],"ShiftRight":[0,32],"Slash":[1,56],"Space":[1,44],"Tab":[1,43]};
        let active = null, lastTs = 0;
        const flushDelay = () => {
          if (!active || !active.length || !lastTs) return;
          const now = performance.now();
          let d = Math.round(now - lastTs);
          if (d < 0) d = 0; if (d > 65535) d = 65535;
          active[active.length - 1].DelayAfterMs = d;
        };
        window.DotJazzMacroRec = {
          start: function () { active = []; lastTs = performance.now(); return true; },
          stop: function () {
            flushDelay();
            const steps = active || [];
            active = null;
            return steps;
          },
          recording: function () { return active !== null; },
        };
        function push(e, press) {
          const kv = KEYS[e.code];
          if (!kv) return;
          e.preventDefault();
          flushDelay();
          active.push({ Press: press, KeyType: kv[0], Value: kv[1], DelayAfterMs: 0 });
          lastTs = performance.now();
        }
        // capture=true so we run before the board's own key handlers and can
        // swallow the key without also toggling a preview cap mid-recording.
        window.addEventListener('keydown', e => { if (active && !e.repeat) push(e, true); }, true);
        window.addEventListener('keyup', e => { if (active) push(e, false); }, true);
      })();
