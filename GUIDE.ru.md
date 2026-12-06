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
   - скомпилирует `StatusFixerHelper.exe`;
   - соберёт Vencord;
   - закроет Discord, пропатчит его и запустит снова;
   - добавит helper в автозапуск Windows.
4. Discord → **Settings → Vencord → Plugins → StatusFixer**. Плагин включён по
   умолчанию, но проверь.
5. Discord → **Settings → Activity Privacy → Activity Status** должен быть
   **включён**. Без этого никто не увидит статус.

Если Windows покажет «Windows protected your PC» — **More info → Run anyway**.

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

## Helper

`Install.bat` создаёт:

```text
%LOCALAPPDATA%\Vencord\bin\StatusFixerHelper.exe
%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\StatusFixerHelper.vbs
```

Helper:

- работает в фоне, без окна и без прав администратора;
- слушает только `127.0.0.1:47823`;
- запускается при входе в Windows и остаётся работать после закрытия Discord —
  это нужно для Discord Web в Chrome;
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

Лог:

```text
%LOCALAPPDATA%\Vencord\statusFixer.log
```

---

# Часть 2. Chrome / Edge / Opera (Discord Web)

Для Discord Web используется тот же helper. `Install.bat` уже должен быть
выполнен — он компилирует helper и ставит автозапуск.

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
- Остальные приложения — иконку из `.exe`. Helper вписывает её в квадрат
  256×256 с прозрачным отступом, чтобы она не обрезалась в карточке.
- Для неизвестных приложений иконка один раз загружается на `pomf2.lain.la`.
  Это нужно, потому что Discord проксирует картинки через свой CDN.
- Кэш URL: `%APPDATA%\Vencord\statusFixer-icons.json`.
- Если загрузка выключена или недоступна, используется публичная иконка или
  иконка с инициалами. Вопроса вместо иконки быть не должно.
- Загружается только PNG иконки. Названия окон и их содержимое не загружаются.

Отключить загрузку иконок из `.exe`:

**Use executable icons → выкл.**

Удалить кэш иконок:

```text
%APPDATA%\Vencord\statusFixer-icons.json
```

---

# Как это работает

1. `StatusFixerHelper.exe` опрашивает активное окно Windows через Win32.
2. Vencord-плагин забирает данные у helper по `127.0.0.1:47823`.
3. Плагин патчит `LocalActivityStore.getActivities()` — список активностей,
   который Discord отправляет в статус.
4. Если у активного приложения есть свой Rich Presence (например, VS Code),
   показывается он.
5. RPC фоновых приложений и встроенное определение игр Discord фильтруются.
6. Иконка из `.exe` при необходимости загружается на публичный хост, а в
   активность попадает только URL.
7. Для Discord Web используется тот же helper; браузерное расширение —
   это Vencord Web с плагином StatusFixer.

---

# Частые проблемы

### Статус не меняется в Discord desktop

- Проверь, что плагин StatusFixer включён.
- Проверь **Activity Status** в Discord.
- Перезапусти Discord.
- Запусти `Install.bat` ещё раз после обновления Discord.
- Посмотри `%LOCALAPPDATA%\Vencord\statusFixer.log` — там должно быть
  `Started on 127.0.0.1:47823`.

### «StatusFixerHelper.exe was not found»

Запусти `Install.bat` ещё раз. Файл должен появиться в
`%LOCALAPPDATA%\Vencord\bin\StatusFixerHelper.exe`.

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
- Проверь `%APPDATA%\Vencord\statusFixer-icons.json`.
- Если `pomf2.lain.la` недоступен, включи/выключи **Use executable icons**
  или подожди; будет публичная иконка или инициалы.

### Не хочу, чтобы иконки куда-то загружались

Выключи **Use executable icons**. Известные приложения будут использовать
публичный набор, остальные — инициалы.

---

# Удаление

## Discord desktop

1. Отключи StatusFixer в Vencord или запусти Vencord uninstaller.
2. Останови helper: `browser\Stop-Helper.bat`.
3. Удали автозапуск:
   `%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\StatusFixerHelper.vbs`.
4. При желании удали:
   `%LOCALAPPDATA%\Vencord\bin\StatusFixerHelper.exe`;
   `%LOCALAPPDATA%\Vencord\src\userplugins\statusFixer`;
   `%APPDATA%\Vencord\statusFixer-icons.json`.

## Chrome

Удали Vencord Web на `chrome://extensions` (или в `about:debugging` в Firefox).
Папку с распакованным расширением можно удалить после этого.

---

# Пересборка

## Desktop

После изменения плагина:

1. Скопируй `plugins/*` в
   `%LOCALAPPDATA%\Vencord\src\userplugins\statusFixer\`
   (или просто запусти `Install.bat`).
2. Запусти `Install.bat` ещё раз — он пересоберёт Vencord и helper.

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
  native/                     исходник helper (C#)
  browser/                    готовые Chrome/Firefox/userscript сборки
```

---

# Примечания

- Это неофициальный плагин. Discord обычно не банит за Vencord, но используй
  на свой страх и риск.
- Helper не требует прав администратора и слушает только `127.0.0.1`.
- Vencord и Vencord Web распространяются под GPL-3.0; проект StatusFixer —
  MIT. Подробности в `THIRD_PARTY_NOTICES.md`.
- Не удаляй и не перемещай папку `%LOCALAPPDATA%\Vencord` — Discord загружает
  модификацию оттуда.
