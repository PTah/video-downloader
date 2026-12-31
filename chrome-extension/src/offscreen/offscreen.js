chrome.runtime.onMessage.addListener((message, _sender, sendResponse) => {
  if (message?.type === "yurudo/offscreen-hls-start") {
    runHlsJob(message)
      .then((downloadId) => {
        chrome.runtime.sendMessage({
          type: "yurudo/offscreen-hls-done",
          jobKey: message.jobKey,
          ok: true,
          downloadId,
        });
      })
      .catch((err) => {
        chrome.runtime.sendMessage({
          type: "yurudo/offscreen-hls-done",
          jobKey: message.jobKey,
          ok: false,
          error: err instanceof Error ? err.message : String(err),
        });
      });
    sendResponse({ accepted: true });
    return false;
  }
  return false;
});

async function runHlsJob(message) {
  const { downloadHlsViaIdb } = await import("../lib/hls-idb.js");
  const blob = await downloadHlsViaIdb(
    message.jobKey,
    message.masterUrl,
    message.referer,
    (msg) => console.log("[offscreen HLS]", msg),
  );

  const objectUrl = URL.createObjectURL(blob);
  const downloadId = await new Promise((resolve, reject) => {
    chrome.downloads.download(
      { url: objectUrl, filename: message.fileName, saveAs: false },
      (id) => {
        setTimeout(() => URL.revokeObjectURL(objectUrl), 120_000);
        const err = chrome.runtime.lastError;
        if (err || id === undefined) {
          reject(new Error(err?.message ?? "download failed"));
          return;
        }
        resolve(id);
      },
    );
  });
  return downloadId;
}
