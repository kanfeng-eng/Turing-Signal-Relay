mergeInto(LibraryManager.library, {
  RelayObserverMessage: function (state, tick, durationTicks, frames, playing, message) {
    window.dispatchEvent(new CustomEvent('tsr-unity-message', { detail: {
      state: UTF8ToString(state), tick: tick, durationTicks: durationTicks,
      frames: frames, playing: playing === 1, message: UTF8ToString(message)
    } }));
  }
});
