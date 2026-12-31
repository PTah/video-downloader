/**
 * Wait until chrome.downloads reports complete or interrupted.
 * @param {number} downloadId
 * @param {AbortSignal} [signal]
 */
export function waitForDownloadComplete(downloadId, signal) {
  return new Promise((resolve, reject) => {
    const onChanged = (delta) => {
      if (delta.id !== downloadId) {
        return;
      }
      if (delta.state?.current === "complete") {
        cleanup();
        resolve(downloadId);
      } else if (
        delta.state?.current === "interrupted" ||
        delta.error?.current
      ) {
        cleanup();
        reject(new Error(delta.error?.current ?? "Download interrupted"));
      }
    };

    const onAbort = () => {
      chrome.downloads.cancel(downloadId).catch(() => {});
      cleanup();
      reject(new DOMException("Aborted", "AbortError"));
    };

    function cleanup() {
      chrome.downloads.onChanged.removeListener(onChanged);
      signal?.removeEventListener("abort", onAbort);
    }

    signal?.addEventListener("abort", onAbort, { once: true });
    chrome.downloads.onChanged.addListener(onChanged);

    chrome.downloads.search({ id: downloadId }, (items) => {
      const item = items[0];
      if (!item) {
        cleanup();
        reject(new Error("Download not found"));
        return;
      }
      if (item.state === "complete") {
        cleanup();
        resolve(downloadId);
      } else if (item.state === "interrupted") {
        cleanup();
        reject(new Error(item.error ?? "Download interrupted"));
      }
    });
  });
}

/**
 * @param {number} downloadId
 * @param {AbortSignal} [signal]
 * @param {(bytesReceived: number, totalBytes: number) => void} [onProgress]
 */
export function trackDownloadProgress(downloadId, signal, onProgress) {
  if (!onProgress) {
    return () => {};
  }

  const onChanged = (delta) => {
    if (delta.id !== downloadId) {
      return;
    }
    if (delta.bytesReceived || delta.totalBytes) {
      chrome.downloads.search({ id: downloadId }, (items) => {
        const item = items[0];
        if (item) {
          onProgress(item.bytesReceived ?? 0, item.totalBytes ?? 0);
        }
      });
    }
  };

  chrome.downloads.onChanged.addListener(onChanged);
  signal?.addEventListener(
    "abort",
    () => chrome.downloads.onChanged.removeListener(onChanged),
    { once: true },
  );

  return () => chrome.downloads.onChanged.removeListener(onChanged);
}
