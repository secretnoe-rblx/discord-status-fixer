# StatusFixer — установка и настройка

StatusFixer показывает в Discord приложение, которое сейчас в фокусе.

- Открыт Chrome → в статусе **Google Chrome** (и иконка Chrome).
- Открыта игра → игра и её иконка.
- Открыт VS Code, и расширение VS Code отправило Rich Presence → показывается **присутствие от VS Code**.
- Открыт Chrome, а VS Code просто работает в фоне → показывается **Chrome**, а не устаревший статус VS Code.
- Открыт Discord → **Discord** (если не выключено в настройках).

Discord-версия работает через Vencord. Есть также браузерная версия для
Discord Web в Chrome/Edge/Firefox.

---

## Что понадобится

- Windows 10 или 11.
- Discord desktop и/или Discord Web в браузере.
- Интернет на время установки.
- 5–10 минут.
- Node.js 22+ и Git. Если их нет, `Install.bat` попробует поставить их через
  `winget` (может появиться UAC).

Для Chrome: один раз загрузить unpacked-расширение вручную — Chrome не
разрешает ставить такие расширения полностью молча.

---

# Часть 1. Discord desktop (Vencord)

## Установка

1. Скачай папку репозитория целиком (или `git clone`).
2. Запусти **`Install.bat`**.
3. Дождись окончания. Установщик:
   - проверит Node.js и Git;
   - скачает/обновит Vencord в `%LOCALAPPDATA%\Vencord`;
   - скопирует плагин StatusFixer;
   - соберёт Vencord;
   - закроет Discord, пропатчит его и запустит снова.
4. Discord → **Settings → Vencord → Plugins → StatusFixer**. Плагин включён по
   умолчанию, но проверь.
5. Discord → **Settings → Activity Privacy → Activity Status** должен быть
   **включён**. Без этого никто не увидит статус.

Если Windows покажет «Windows protected your PC» — **More info → Run anyway**.

В desktop-версии определение активного окна работает **внутри Discord**: плагин
запускает скрытый PowerShell-воркер как дочерний процесс Discord. Отдельного
`StatusFixerHelper.exe`, фоновой службы и локального HTTP-сервера нет. Когда
Discord закрывается, воркер завершается вместе с ним.

## Проверка

Переключись между Chrome, Discord и другим приложением. Через 1–2 секунды
статус должен смениться. В профиле (поповер пользователя) должна быть карточка
«Playing …» с иконкой приложения.

Первый запуск нового приложения может занять пару секунд: helper извлекает
иконку из `.exe` и один раз загружает её на публичный хост, чтобы Discord мог её
показать. Дальше иконка берётся из кэша.

## После обновления Discord

Discord заменяет `app.asar`, поэтому Vencord нужно пропатчить заново. Просто
запусти **`Install.bat`** ещё раз. Это занимает меньше минуты.

## Как работает определение в desktop

Плагин раз в 2 секунды просит нативный мост внутри Discord определить активное
окно. Мост использует Win32 через встроенный C#-код и не открывает сетевых
портов.

Файлы:

```text
%LOCALAPPDATA%\Vencord\statusFixer\foreground.ps1
%LOCALAPPDATA%\Vencord\statusFixer-native.log
```

`foreground.ps1` создаётся автоматически при запуске плагина. Лог помогает
диагностировать запуск: в нём должны быть строки `worker started` и название
активного процесса.

## Helper для Discord Web

Helper нужен **только** для Discord Web в Chrome/Edge/Firefox: расширение не
имеет доступа к Win32 и не может само узнать активное окно. Для desktop он не
используется.

Установить helper для браузера:

```text
browser\Install-Helper.bat
```

Скрипт компилирует `StatusFixerHelper.exe`, добавляет автозапуск Windows и
запускает его. Helper:

- работает в фоне, без окна и без прав администратора;
- слушает только `127.0.0.1:47823`;
- остаётся работать после закрытия Discord — это нужно для Discord Web;
- не логинится в Discord, не читает токен и не отправляет сообщения;
- сам статус публикует Discord через Vencord, helper только отдаёт данные об
  активном окне и иконку.

Остановить helper:

```text
browser\Stop-Helper.bat
```

Запустить снова:

```text
browser\Start-Helper.vbs
```

Лог web-helper:

```text
%LOCALAPPDATA%\Vencord\statusFixer.log
```

---

# Часть 2. Chrome / Edge / Opera (Discord Web)

Для Discord Web нужен helper, потому что Chrome-расширение не может читать Win32.
Установи его отдельно:

```text
browser\Install-Helper.bat
```

Desktop-версии этот helper не нужен.

## Установка расширения

1. Распакуй **`browser\extension-chrome.zip`** в постоянную папку, например:

   ```text
   C:\Users\ИМЯ\Documents\StatusFixer-extension
   ```

   Не удаляй и не перемещай эту папку: Chrome загружает расширение прямо из неё.

2. Открой `chrome://extensions` (или `edge://extensions`).
3. Включи **Developer mode**.
4. Нажми **Load unpacked** и выбери папку, в которой лежит `manifest.json`.
5. Открой https://discord.com/app и обнови вкладку.
6. Discord → **Settings → Vencord → Plugins → StatusFixer** — включён.
7. Если Chrome спросит разрешение на доступ к локальной сети — **разреши**.
   Helper работает на `127.0.0.1:47823`.

Если уже установлено другое Vencord Web-расширение (например, AutoCompress
browser), сначала удали/отключи его: две копии Vencord конфликтуют.

Chrome не даёт установить unpacked-расширение совсем без действий. Это
единственный ручной шаг; после загрузки Chrome его помнит.

## Если статус в Chrome не меняется

- Проверь, что helper запущен: `browser\Start-Helper.vbs`.
- Проверь, что вкладка Discord Web открыта.
- Обнови вкладку Discord Web после установки расширения.
- Проверь `chrome://extensions`: Vencord Web должен быть включён.
- Разреши Discord доступ к локальной сети, если Chrome спросил.
- Убедись, что не загружены две копии Vencord Web.

## Firefox

1. Распакуй `browser\extension-firefox.zip`.
2. Открой `about:debugging#/runtime/this-firefox`.
3. **Load Temporary Add-on** → выбери `manifest.json`.
4. Открой https://discord.com/app.

Временное дополнение исчезнет после перезапуска Firefox. Для постоянной
установки нужна подпись дополнения.

## Userscript

Можно установить `browser\Vencord.user.js` в Tampermonkey/Violentmonkey.
Userscript-версия может упираться в CSP Discord при обращении к helper; если
статус не работает, используй Chrome/Firefox-расширение.

---

# Настройки StatusFixer

Discord → **Settings → Vencord → Plugins → StatusFixer**.

| Настройка | По умолчанию | Что делает |
|---|---|---|
| Poll interval | 2 сек | Как часто проверять активное окно |
| Show window/tab title | выкл | Добавлять название вкладки/документа в статус. Может раскрывать личные данные |
| Hide when idle | вкл | Убирать статус при бездействии |
| Idle minutes | 10 | Через сколько минут бездействия убирать статус |
| Show Discord | вкл | Показывать «Discord», когда открыт сам Discord |
| Use app icons | вкл | Показывать иконку приложения в карточке |
| Use executable icons | вкл | Брать иконку из `.exe`, центрировать с отступом и один раз загружать на `pomf2.lain.la`. Только иконка, без содержимого окон. Если выключить — будет публичный набор иконок или инициалы |
| Excluded processes | пусто | Процессы, которые не показывать, по одному на строку |
| Custom names | пусто | Свои названия: `chrome.exe=Google Chrome` |
| Debug | выкл | Логировать решения в консоль Vencord |

«Activity Status» в Discord должен быть включён.

---

# Иконки

- Игры используют штатную иконку Discord.
- Остальные приложения — иконку из `.exe`. Нативный мост вписывает её в квадрат
  256×256 с прозрачным отступом, чтобы она не обрезалась в карточке.
- Для неизвестных приложений иконка один раз загружается на `pomf2.lain.la`.
  Это нужно, потому что Discord проксирует картинки через свой CDN.
- Кэш URL: `%LOCALAPPDATA%\Vencord\statusFixer-icons.json` (desktop) или
  `%APPDATA%\Vencord\statusFixer-icons.json` (web-helper).
- Если загрузка выключена или недоступна, используется публичная иконка или
  иконка с инициалами. Вопроса вместо иконки быть не должно.
- Загружается только PNG иконки. Названия окон и их содержимое не загружаются.

Отключить загрузку иконок из `.exe`:

**Use executable icons → выкл.**

Удалить кэш иконок:

```text
%LOCALAPPDATA%\Vencord\statusFixer-icons.json
%APPDATA%\Vencord\statusFixer-icons.json
```

---

# Как это работает

## Discord desktop

1. Плагин запускает скрытый нативный мост внутри процесса Discord. Мост
   опрашивает активное окно Windows через Win32 (C# через PowerShell).
2. Плагин патчит `LocalActivityStore.getActivities()` — список активностей,
   который Discord отправляет в статус.
3. Если у активного приложения есть свой Rich Presence (например, VS Code),
   показывается он.
4. RPC фоновых приложений и встроенное определение игр Discord фильтруются.
5. Иконка из `.exe` при необходимости загружается на публичный хост, а в
   активность попадает только URL.
6. Когда Discord закрывается, нативный воркер завершается вместе с ним. Отдельного
   приложения, службы или локального HTTP-сервера нет.

## Discord Web

1. `StatusFixerHelper.exe` (устанавливается отдельно через
   `browser\Install-Helper.bat`) опрашивает активное окно Windows через Win32.
2. Vencord Web-плагин забирает данные у helper по `127.0.0.1:47823`.
3. Дальше логика та же: фильтрация RPC, определение игр, иконки.
4. Helper нужен только потому, что Chrome-расширение не имеет доступа к Win32.

---

# Частые проблемы

### Статус не меняется в Discord desktop

- Проверь, что плагин StatusFixer включён.
- Проверь **Activity Status** в Discord.
- Перезапусти Discord.
- Запусти `Install.bat` ещё раз после обновления Discord.
- Посмотри `%LOCALAPPDATA%\Vencord\statusFixer-native.log` — там должны быть
  `worker started` и название активного процесса.

### «built-in native detection did not start»

Перезапусти Discord. Если не помогло — запусти `Install.bat` ещё раз и посмотри
`%LOCALAPPDATA%\Vencord\statusFixer-native.log`: в нём будет ошибка PowerShell
или компилятора.

### VS Code перебивает Chrome, когда Chrome в фокусе

- Убедись, что Discord перезапущен после установки.
- Включи **Debug** в настройках плагина и посмотри консоль Vencord.
- Если приложение отправляет RPC из процесса с другим именем, добавь
  соответствие в **Custom names**.

### В фоне запущена игра, и она показывается вместо Chrome

- Убедись, что плагин включён и Discord перезапущен.
- Плагин фильтрует `LocalActivityStore`; после обновления Discord запусти
  `Install.bat` снова.

### В Chrome статус не меняется

- Helper запущен? `browser\Start-Helper.vbs`.
- Discord Web открыт и обновлён после установки расширения?
- Разрешение на локальную сеть для Discord выдано?
- Нет второй копии Vencord Web?
- Vencord Web включён в `chrome://extensions`?

### Иконка всё ещё вопрос

- Включи **Use app icons**.
- Первый фокус на новом приложении может занять несколько секунд.
- Проверь `%LOCALAPPDATA%\Vencord\statusFixer-icons.json` (desktop) или
  `%APPDATA%\Vencord\statusFixer-icons.json` (web-helper).
- Если `pomf2.lain.la` недоступен, включи/выключи **Use executable icons**
  или подожди; будет публичная иконка или инициалы.

### Не хочу, чтобы иконки куда-то загружались

Выключи **Use executable icons**. Известные приложения будут использовать
публичный набор, остальные — инициалы.

---

# Удаление

## Discord desktop

1. Отключи StatusFixer в Vencord или запусти Vencord uninstaller.
2. Нативный воркер завершается вместе с Discord. Отдельный helper для desktop
   не устанавливается.
3. При желании удали:
   `%LOCALAPPDATA%\Vencord\src\userplugins\statusFixer`;
   `%LOCALAPPDATA%\Vencord\statusFixer`;
   `%LOCALAPPDATA%\Vencord\statusFixer-native.log`;
   `%LOCALAPPDATA%\Vencord\statusFixer-icons.json`;
   `%APPDATA%\Vencord\statusFixer-icons.json`.

## Discord Web

1. Останови helper: `browser\Stop-Helper.bat`.
2. Удали автозапуск:
   `%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\StatusFixerHelper.vbs`.
3. При желании удали `%LOCALAPPDATA%\Vencord\bin\StatusFixerHelper.exe`.
4. Удали Vencord Web на `chrome://extensions` (или в `about:debugging` в Firefox).
   Папку с распакованным расширением можно удалить после этого.

---

# Пересборка

## Desktop

После изменения плагина:

1. Скопируй `plugins/*` в
   `%LOCALAPPDATA%\Vencord\src\userplugins\statusFixer\`
   (или просто запусти `Install.bat`).
2. Запусти `Install.bat` ещё раз — он пересоберёт Vencord.

Если менял `native/StatusFixerHelper.cs`, сначала перегенерируй встроенный мост:

```text
node tools\build-powershell.mjs
```

Затем снова запусти `Install.bat`.

## Browser

После изменения плагина:

1. Убедись, что Vencord и плагин установлены (`Install.bat`).
2. Запусти:

   ```text
   browser\build-browser.ps1
   ```

3. Обновятся `extension-chrome.zip`, `extension-firefox.zip` и
   `Vencord.user.js` в папке `browser`.

---

# Структура проекта

```text
StatusFixer/
  Install.bat                 установка desktop-версии
  install.ps1                 установщик
  README.md                   английская документация
  GUIDE.ru.md                 этот гайд
  plugins/                    исходники Vencord-плагина
  native/                     исходник C# для web-helper
  tools/                      генератор встроенного нативного моста
  browser/                    готовые Chrome/Firefox/userscript сборки
```

---

# Примечания

- Это неофициальный плагин. Discord обычно не банит за Vencord, но используй
  на свой страх и риск.
- Desktop-версия запускает скрытый PowerShell-воркер как дочерний процесс
  Discord. Он не слушает порты, не требует прав администратора и завершается
  вместе с Discord.
- Web-helper не требует прав администратора и слушает только `127.0.0.1`.
- Vencord и Vencord Web распространяются под GPL-3.0; проект StatusFixer —
  MIT. Подробности в `THIRD_PARTY_NOTICES.md`.
- Не удаляй и не перемещай папку `%LOCALAPPDATA%\Vencord` — Discord загружает
  модификацию оттуда.
