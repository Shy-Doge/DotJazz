      // File download for settings export: Blazor WASM has no file API, so
      // hand the serialized JSON to a transient <a download>.
      window.DotJazzFiles = {
        download: function (name, text) {
          const blob = new Blob([text], { type: 'application/json' });
          const a = document.createElement('a');
          a.href = URL.createObjectURL(blob);
          a.download = name;
          a.click();
          URL.revokeObjectURL(a.href);
        },
      };

      // Macro recorder: mirrors the vendor "record" flow. While active it
      // listens for keydown/keyup, maps e.code to the wire key {type,value}
      // (0 = modifier bit, 1 = HID usage, 7 = app menu) and records press /
      // release events. The gap between events lands on the PRECEDING step's
      // delay (that is where the wire puts it), so playback timing is kept.
      // stop() hands back an array shaped for MouseMacroStep.
