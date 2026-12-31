# yt-dlp в PowerShell — для тех, кто не дружит с компьютером

Эта инструкция нужна, если вы хотите скачать ролик с YouTube программой **yt-dlp**. Окно, в котором вводят команды, называется **PowerShell**. Ниже каждый шаг расписан так, чтобы его можно было повторить без опыта.

Программа бесплатная. Скачивайте только ролики, на которые у вас есть право: свои записи, материалы с разрешением автора, открытые лицензии. Не распространяйте чужие фильмы и платные курсы.

## Что понадобится

1. Компьютер с **Windows 10 или 11**.
2. Интернет.
3. Программа **yt-dlp** — она скачивает ролик.
4. Программа **ffmpeg** — она склеивает картинку и звук в один файл `.mp4`. Без неё часть роликов сохранится двумя файлами или без звука.
5. Программа **Node.js** версии 22 или новее — она нужна yt-dlp, чтобы скачивать ролики с YouTube.

Отдельно ставить Python не нужно, если берёте готовый `yt-dlp.exe`.

Если вам проще пользоваться окном, а не командами, поставьте программу **Yurudo**: она сама скачает yt-dlp, ffmpeg и Node.js, качает открытые ролики без входа и сама берёт cookies, если ролик без аккаунта не открывается. Расширение Chrome для окна Yurudo не нужно. Эта страница — только про ручной запуск yt-dlp.

## Шаг 1. Открыть PowerShell

1. Нажмите клавишу **Windows** (кнопка с флажком) или кнопку «Пуск».
2. Наберите на клавиатуре: `PowerShell`
3. Откройте **Windows PowerShell** обычным щелчком. Права администратора не нужны.

Появится синее или чёрное окно. В нём можно вставлять команды: правая кнопка мыши обычно вставляет текст. После команды нажимайте **Enter**.

## Шаг 2. Установить yt-dlp, ffmpeg и Node.js

Скопируйте строку целиком, вставьте в PowerShell и нажмите Enter:

```powershell
winget install --id yt-dlp.yt-dlp -e --accept-package-agreements --accept-source-agreements
```

Дождитесь окончания. Если Windows спросит разрешение — согласитесь.

Затем так же установите ffmpeg и Node.js:

```powershell
winget install --id Gyan.FFmpeg -e --accept-package-agreements --accept-source-agreements
winget install --id OpenJS.NodeJS.LTS -e --accept-package-agreements --accept-source-agreements
```

Закройте окно PowerShell и откройте его снова. Иначе компьютер ещё не увидит новые программы.

Проверка — три команды по очереди:

```powershell
yt-dlp --version
ffmpeg -version
node --version
```

Если в ответ появились номера версий, установка удалась. У Node.js должно быть **v22** или новее.

### Если `winget` не найден

1. Откройте в браузере: [https://github.com/yt-dlp/yt-dlp/releases/latest](https://github.com/yt-dlp/yt-dlp/releases/latest)
2. Скачайте файл **`yt-dlp.exe`**.
3. Создайте папку, например `C:\Tools\yt-dlp`, и положите туда `yt-dlp.exe`.
4. Скачайте ffmpeg для Windows (сборка Gyan): [https://www.gyan.dev/ffmpeg/builds/](https://www.gyan.dev/ffmpeg/builds/) — пакет **ffmpeg-release-essentials.zip**.
5. Распакуйте zip и скопируйте `ffmpeg.exe` в ту же папку `C:\Tools\yt-dlp`.
6. Скачайте Node.js 22 или новее: [https://nodejs.org/](https://nodejs.org/) — установщик **LTS** для Windows. После установки закройте и снова откройте PowerShell.
7. В PowerShell перейдите в эту папку:

```powershell
cd C:\Tools\yt-dlp
```

Дальше вместо `yt-dlp` пишите `.\yt-dlp.exe`.

## Шаг 3. Выбрать папку для роликов

Например, папка «Видео» текущего пользователя:

```powershell
cd $HOME\Videos
```

Можно создать свою папку:

```powershell
mkdir $HOME\Videos\YouTube
cd $HOME\Videos\YouTube
```

## Шаг 4. Скачать один ролик

1. Откройте ролик в браузере.
2. Скопируйте адрес из строки браузера (Ctrl+C). Адрес обычно начинается с `https://www.youtube.com/watch?v=` или `https://youtu.be/`.
3. В PowerShell вставьте команду, подставив свой адрес **в кавычках**:

```powershell
yt-dlp --js-runtimes node -f "bv*[ext=mp4]+ba[ext=m4a]/b[ext=mp4]/b" --merge-output-format mp4 "https://www.youtube.com/watch?v=XXXXXXXXXXX"
```

Что означают ключи:

- `-f "..."` — взять лучшее видео mp4 и звук m4a, иначе любой подходящий файл;
- `--merge-output-format mp4` — склеить в один `.mp4`;
- кавычки вокруг адреса обязательны.

Дождитесь строки вроде `100%`. Файл появится в текущей папке. Имя файла программа возьмёт из названия ролика.

Простой вариант, если предыдущая команда слишком длинная:

```powershell
yt-dlp --js-runtimes node --merge-output-format mp4 "ВСТАВЬТЕ_ССЫЛКУ_СЮДА"
```

## Шаг 5. Скачать только звук

```powershell
yt-dlp --js-runtimes node -x --audio-format mp3 "ВСТАВЬТЕ_ССЫЛКУ_СЮДА"
```

## Шаг 6. Плейлист

Ссылка на плейлист содержит `list=`. Пример:

```powershell
yt-dlp --js-runtimes node --yes-playlist --merge-output-format mp4 "https://www.youtube.com/playlist?list=XXXXXXXX"
```

Чтобы скачать только первые 5 роликов:

```powershell
yt-dlp --js-runtimes node --yes-playlist --playlist-end 5 --merge-output-format mp4 "https://www.youtube.com/playlist?list=XXXXXXXX"
```

Не ставьте огромные плейлисты «на ночь», если не уверены в свободном месте на диске.

## Шаг 7. Обновить yt-dlp

YouTube часто меняет защиту. Если вчера работало, а сегодня ошибка — сначала обновите программу:

```powershell
winget upgrade --id yt-dlp.yt-dlp -e
```

Если ставили `yt-dlp.exe` вручную:

```powershell
.\yt-dlp.exe -U
```

Закройте и снова откройте PowerShell, затем повторите скачивание.

## Если ролик не качается

1. Обновите yt-dlp (шаг 7).
2. Проверьте, что ссылка открывается в браузере. Для обычного открытого ролика вход не нужен.
3. Если ролик «только для вошедших» или с возрастным ограничением, можно взять cookies из браузера, где вы уже вошли в YouTube. **Закройте Chrome полностью**, затем:

```powershell
yt-dlp --js-runtimes node --cookies-from-browser chrome --merge-output-format mp4 "ВСТАВЬТЕ_ССЫЛКУ_СЮДА"
```

Для Edge замените `chrome` на `edge`. Передавать cookies стоит только для таких роликов. Частая передача входа аккаунта в yt-dlp может привести к ограничениям аккаунта. Окно Yurudo само берёт cookies только когда ролик без входа не открывается.

4. Сообщение `Sign in to confirm you're not a bot` значит, что YouTube просит подтвердить, что вы человек. Подождите, смените сеть или обновите yt-dlp. Не подставляйте cookies аккаунта ради этой проверки.
5. Сообщение, что команда `yt-dlp` не найдена: закройте PowerShell, откройте заново. Если ставили вручную — сначала `cd` в папку с `yt-dlp.exe`.

## Как понять, что всё получилось

- PowerShell снова показывает приглашение и путь к папке.
- В выбранной папке лежит файл `.mp4` или `.mp3`.
- Файл открывается в проигрывателе Windows и есть звук.

## Краткая шпаргалка

```powershell
# открыть папку Видео
cd $HOME\Videos

# скачать ролик в mp4
yt-dlp --js-runtimes node --merge-output-format mp4 "ССЫЛКА"

# скачать звук mp3
yt-dlp --js-runtimes node -x --audio-format mp3 "ССЫЛКА"

# обновить программу
winget upgrade --id yt-dlp.yt-dlp -e
```
