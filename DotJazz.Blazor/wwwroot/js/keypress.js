
      // Live key-press animation from DOM events: Chrome hides system
      // keyboards from WebHID (anti-keylogger), so HID report sniffing can
      // never see typing — but keydown/keyup already carry the physical key
      // in event.code (layout-independent). Map it to the preview's
      // data-keycode HID usage and toggle .pressed.
      (function () {
        const HID = {
          Escape: 0x29, Digit1: 0x1e, Digit2: 0x1f, Digit3: 0x20, Digit4: 0x21, Digit5: 0x22,
          Digit6: 0x23, Digit7: 0x24, Digit8: 0x25, Digit9: 0x26, Digit0: 0x27, Minus: 0x2d, Equal: 0x2e, Backspace: 0x2a,
          Tab: 0x2b, KeyQ: 0x14, KeyW: 0x1a, KeyE: 0x08, KeyR: 0x15, KeyT: 0x17, KeyY: 0x1c, KeyU: 0x18, KeyI: 0x0c, KeyO: 0x12, KeyP: 0x13,
          BracketLeft: 0x2f, BracketRight: 0x30, Enter: 0x28,
          CapsLock: 0x39, KeyA: 0x04, KeyS: 0x16, KeyD: 0x07, KeyF: 0x09, KeyG: 0x0a, KeyH: 0x0b, KeyJ: 0x0d, KeyK: 0x0e, KeyL: 0x0f,
          Semicolon: 0x33, Quote: 0x34, Backquote: 0x35, Backslash: 0x31,
          ShiftLeft: 0xe1, KeyZ: 0x1d, KeyX: 0x1b, KeyC: 0x06, KeyV: 0x19, KeyB: 0x05, KeyN: 0x11, KeyM: 0x10,
          Comma: 0x36, Period: 0x37, Slash: 0x38, ShiftRight: 0xe5,
          ControlLeft: 0xe0, MetaLeft: 0xe3, AltLeft: 0xe2, Space: 0x2c, AltRight: 0xe6, MetaRight: 0xe7, ContextMenu: 0xed, ControlRight: 0xe4,
          F1: 0x3a, F2: 0x3b, F3: 0x3c, F4: 0x3d, F5: 0x3e, F6: 0x3f, F7: 0x40, F8: 0x41, F9: 0x42, F10: 0x43, F11: 0x44, F12: 0x45,
          PrintScreen: 0x46, ScrollLock: 0x47, Pause: 0x48,
          Insert: 0x49, Home: 0x4a, PageUp: 0x4b, Delete: 0x4c, End: 0x4d, PageDown: 0x4e,
          ArrowRight: 0x4f, ArrowLeft: 0x50, ArrowDown: 0x51, ArrowUp: 0x52,
          NumLock: 0x53, NumpadDivide: 0x54, NumpadMultiply: 0x55, NumpadSubtract: 0x56,
          Numpad7: 0x5f, Numpad8: 0x60, Numpad9: 0x61, NumpadAdd: 0x57,
          Numpad4: 0x5c, Numpad5: 0x5d, Numpad6: 0x5e,
          Numpad1: 0x59, Numpad2: 0x5a, Numpad3: 0x5b, NumpadEnter: 0x58,
          Numpad0: 0x62, NumpadDecimal: 0x63,
        };
        const el = code => document.querySelector(`.key[data-keycode="${code.toString(16).padStart(2, '0')}"]`);
        document.addEventListener('keydown', e => {
          if (e.repeat) return;                       // auto-repeat: keep it pressed already
          const c = HID[e.code], k = c && el(c);
          if (k) { k.classList.add('pressed'); DotJazzPress(k); }
        });
        document.addEventListener('keyup', e => {
          const c = HID[e.code];
          if (c) el(c)?.classList.remove('pressed');
        });
        // keyup never arrives for keys held while the window loses focus.
        addEventListener('blur', () =>
          document.querySelectorAll('.key.pressed').forEach(k => k.classList.remove('pressed')));
      })();
