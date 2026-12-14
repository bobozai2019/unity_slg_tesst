mergeInto(LibraryManager.library, {
  WorldIdleTransfer: function (address) {
    var state = Module['worldIdle'];
    if (!address) {
      if (state) state.cancel();
      return 0;
    }
    if (!state) {
      state = Module['worldIdle'] = { active: null, resume: 0, stopped: false };
      state.cancel = function () {
        state.resume = performance.now() + 2000;
        if (state.active) state.active.abort();
      };
      ['pointerdown', 'touchstart', 'wheel', 'keydown', 'visibilitychange'].forEach(function (name) {
        document.addEventListener(name, state.cancel, {capture: true, passive: true});
      });
      window.addEventListener('pagehide', state.cancel);
      window.addEventListener('offline', state.cancel);
      if (navigator.connection && navigator.connection.addEventListener)
        navigator.connection.addEventListener('change', state.cancel);
      state.stopped = !window.AbortController || new URLSearchParams(location.search).get('idle') === '0';
    }
    var link = navigator.connection;
    if (state.active || state.stopped || document.hidden || navigator.onLine === false ||
        performance.now() < state.resume || (link && (link.saveData ||
        /2g|3g/.test(link.effectiveType) || (link.downlink > 0 && link.downlink < 2)))) return 0;
    var url = new URL(UTF8ToString(address), document.baseURI);
    if (url.origin !== location.origin || !/\/tile-\d+-\d+\.bundle\?v=[a-f0-9]{64}$/.test(url.href)) return 0;
    var controller = state.active = new AbortController();
    var timer = setTimeout(function () { controller.abort(); }, 12000);
    // Let the HTTP cache retain the response, never pass speculative bytes to the Unity heap.
    fetch(url.href, {signal: controller.signal, priority: 'low', mode: 'same-origin'})
      .then(function (response) {
        if (!response.ok) throw Error('idle ' + response.status);
        return response.arrayBuffer();
      }).catch(function (error) {
        if (error.name !== 'AbortError') state.stopped = true;
      }).finally(function () {
        clearTimeout(timer);
        state.active = null;
      });
    return 1;
  }
});
