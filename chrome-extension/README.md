# Yurudo — расширение Chrome / Яндекс Браузера

**Версия 0.4.5**

Расширение скачивает видео с **YouTube** и **RuTube** прямо из браузера. Командная строка для обычной установки не нужна.

Это **отдельный** способ скачивания. Для оконной программы `Yurudo.exe` расширение **не нужно**.

Расширение может брать cookies текущей сессии браузера (`credentials: include`). Если вы вошли в YouTube в этом же Chrome или Яндекс Браузере, расширение может передать этот вход. Отдельный файл cookies указывать не нужно.

Скачать архив: [релиз chrome-extension-v0.4.5](https://github.com/PTah/video-downloader/releases/tag/chrome-extension-v0.4.5) → файл `yurudo-chrome-v0.4.5.zip`.

## Установка без командной строки

Нужен **Google Chrome** или **Яндекс Браузер** на Windows.

1. Скачайте архив расширения (файл `yurudo-chrome-v0.4.5.zip`).
2. Нажмите по архиву правой кнопкой → **Извлечь всё…** → **Извлечь**. Запомните папку, например `Загрузки\yurudo-chrome-v0.4.5`.
3. В Chrome откройте новую вкладку и введите в адресной строке: `chrome://extensions`  
   В Яндекс Браузере: `browser://extensions`
4. Справа вверху включите **Режим разработчика**.
5. Нажмите **Загрузить распакованное расширение**.
6. Укажите папку, куда распаковали архив. Нужна именно та папка, где лежит файл `manifest.json` (рядом с папкой `src` и `icons`).
7. Нажмите значок пазла на панели браузера и закрепите **Yurudo**.

Готово. Расширение установлено.

### Как скачать ролик

1. Откройте страницу ролика YouTube или RuTube.
2. Нажмите значок **Yurudo** на панели браузера  
   **или** кнопку **Yurudo ↓** на самой странице ролика.
3. Выберите качество и нажмите **Скачать**.
4. Файл появится в папке загрузок браузера, обычно внутри подпапки `Yurudo`.

Плейлист: вставьте ссылку, где есть `list=` (YouTube) или `/plst/` (RuTube), нажмите **Разобрать плейлист**, затем скачивание.

Часть роликов (возраст, «только для вошедших») скачается, если вы уже вошли в YouTube в этом же браузере. Тогда расширение использует cookies этого входа.

### Как обновить расширение

Chrome не умеет сам обновлять расширение, установленное из папки.

1. Скачайте новый zip и распакуйте его **поверх** старой папки (или в новую).
2. Откройте `chrome://extensions`.
3. У карточки Yurudo нажмите круглую стрелку **Обновить**.
4. Если ставили в новую папку: удалите старое расширение и снова нажмите **Загрузить распакованное**.

## Установка из git (для разработки)

1. `git clone https://github.com/PTah/video-downloader.git`
2. `chrome://extensions/` → **Режим разработчика** → **Загрузить распакованное** → папка `chrome-extension/`

## Из GitHub Release

1. [Releases](https://github.com/PTah/video-downloader/releases) → тег `chrome-extension-vX.Y.Z`
2. Скачать `yurudo-chrome-vX.Y.Z.zip`, распаковать
3. Дальше шаги 3–7 из раздела «Установка без командной строки»

## Возможности

| Область | Функции |
|--------|---------|
| **YouTube** | страница watch (`ytInitialPlayerResponse`), Innertube (`VISIONOS` и запасные клиенты), geo-bypass (`gl`), качество best/1440/1080/720 |
| **YouTube DASH** | JS remux в один `.mp4` или два файла; parallel Range для `googlevideo` |
| **YouTube плейлисты** | Innertube browse, лимит N, пауза, отмена, архив |
| **RuTube** | API → HLS; File System Access / offscreen+IDB / память |
| **RuTube плейлисты** | `/plst/ID`, `pl_id`+`pl_type` в URL видео |
| **Общее** | Архив video ID, force redownload, подпапка `Yurudo/`, custom filename |
| **Сеть** | HTTP(S) proxy (`chrome.proxy`); cookies текущей сессии браузера; при необходимости Netscape cookies и экспорт cookies браузера |
| **UI** | Popup, content-кнопка «Yurudo ↓», options, прогресс % |
| **Jobs** | Фоновые задачи, badge, уведомления, cancel |
| **Обновления** | Проверка `version.json` на GitHub (уведомление, не автоустановка) |

## Использование

- **Popup** — URL, качество, имя файла, «Скачать» / «Стоп»
- **Кнопка на странице** — YouTube watch/playlist, RuTube video/plst
- **Панель настроек** — длинные плейлисты, экспорт/импорт JSON, архив, proxy
- **RuTube в popup** — при включённом «выбор файла» откроется Save dialog (минимум RAM)

## Обновления и проверка версии

Распакованное расширение **не может** само заменить свой код — ограничение Chrome.

1. Yurudo раз в 12 ч читает [`version.json`](https://raw.githubusercontent.com/PTah/video-downloader/main/chrome-extension/version.json)
2. Если на GitHub новее → badge **↑**, уведомление, блок в настройках
3. Обновление вручную — см. раздел выше

Настоящее автообновление без действий пользователя — только **Chrome Web Store** или корпоративный CRX.

## Сборка zip

```powershell
.\scripts\package-chrome-extension.ps1
```

Smoke-тест:

```powershell
.\scripts\smoke-chrome-extension.ps1
```

## CI

Workflow `.github/workflows/chrome-extension-release.yml` при push в `main` собирает zip и создаёт GitHub Release `chrome-extension-vX.Y.Z`.

## Ограничения

- DASH remux на JS слабее ffmpeg; при ошибке — fallback на `.video.mp4` + `.audio.m4a`
- Очень длинные RuTube HLS могут упираться в память/IDB
- Age-restricted YouTube — нужны cookies текущего браузера, если вы вошли в YouTube в этом браузере
- Расширение не заменяет оконную программу `Yurudo.exe` и не требуется для неё
- Native Messaging к десктопному Yurudo не используется

## Версии

| Версия | Изменения |
|--------|-----------|
| 0.4.5 | Публичная установка: ссылки на GitHub Releases. В документации указано, что расширение необязательно для `Yurudo.exe` и может использовать cookies текущей сессии браузера. |
| 0.4.4 | YouTube: клиент VISIONOS с прямыми URL потоков; запасной разбор `ytInitialPlayerResponse` |
| 0.4.3 | Innertube 403: ytInitialPlayerResponse, SAPISIDHASH, актуальные client versions |
| 0.4.2 | MV3: убраны dynamic `import()` из service worker |
| 0.4.1 | DASH remux: звук на Windows; prefer H.264 + AAC |
| 0.4.0 | Прогресс UI, custom filename, RuTube playlists, CI release |
| 0.3.x | Jobs, archive, offscreen HLS, update checker |
