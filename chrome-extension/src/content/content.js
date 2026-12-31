(function () {
  const BUTTON_ID = "yurudo-download-btn";
  const TOAST_ID = "yurudo-toast";

  if (!document.getElementById(BUTTON_ID)) {
    const btn = document.createElement("button");
    btn.id = BUTTON_ID;
    btn.type = "button";
    btn.textContent = "Yurudo ↓";
    btn.title = "Скачать через Yurudo (фоновая задача)";
    btn.addEventListener("click", onClick);

    if (location.hostname.includes("youtube.com")) {
      mountYouTube(btn);
    } else if (location.hostname.includes("rutube.ru")) {
      mountRutube(btn);
    }
  }

  if (!document.getElementById(TOAST_ID)) {
    const toast = document.createElement("div");
    toast.id = TOAST_ID;
    document.body.appendChild(toast);
  }

  chrome.runtime.onMessage.addListener((message) => {
    if (message?.type === "yurudo/log") {
      showToast(message.message, false, 2500);
    }
    if (message?.type === "yurudo/progress" && message.percent) {
      showToast(`${message.stageLabel ?? "Загрузка"}: ${message.percent}%`, false, 1500);
    }
    if (message?.type === "yurudo/done") {
      if (message.result?.ok) {
        showToast(`Готово: ${message.result.files?.join(", ") ?? "OK"}`, false, 5000);
      } else if (message.result?.error !== "Cancelled") {
        showToast(message.result?.error ?? "Ошибка", true, 6000);
      }
    }
  });
})();

function mountYouTube(btn) {
  if (location.pathname.startsWith("/playlist")) {
    btn.textContent = "Yurudo ↓ плейлист";
  }
  const target =
    document.querySelector("#above-the-fold #menu-container") ??
    document.querySelector("#actions-inner") ??
    document.querySelector("ytd-playlist-panel #container") ??
    document.querySelector("ytd-menu-renderer");
  if (target instanceof HTMLElement) {
    target.prepend(btn);
  }
}

function mountRutube(btn) {
  if (/^\/plst\/\d+/i.test(location.pathname)) {
    btn.textContent = "Yurudo ↓ плейлист";
  }
  const target =
    document.querySelector(".video-page__actions") ??
    document.querySelector(".video-info__actions") ??
    document.querySelector("header");
  if (target instanceof HTMLElement) {
    target.prepend(btn);
  }
}

function onClick() {
  const btn = document.getElementById("yurudo-download-btn");
  if (btn instanceof HTMLButtonElement) {
    btn.disabled = true;
  }

  let pageUrl = location.href;
  if (location.pathname.startsWith("/playlist") && location.search.includes("list=")) {
    pageUrl = location.href;
  }

  showToast("Запуск загрузки…", false, 2000);

  chrome.runtime.sendMessage({ type: "yurudo/download-stream", pageUrl }, (response) => {
    if (btn instanceof HTMLButtonElement) {
      btn.disabled = false;
    }
    if (chrome.runtime.lastError) {
      showToast(chrome.runtime.lastError.message, true, 5000);
      return;
    }
    if (response?.jobId) {
      showToast(`Задача #${response.jobId} — см. badge и уведомление`, false, 4000);
    }
  });
}

function showToast(text, isError, ms) {
  const toast = document.getElementById(TOAST_ID);
  if (!(toast instanceof HTMLElement)) {
    return;
  }
  toast.textContent = text;
  toast.classList.toggle("error", Boolean(isError));
  toast.classList.add("visible");
  clearTimeout(showToast._timer);
  showToast._timer = setTimeout(() => {
    toast.classList.remove("visible");
  }, ms);
}
