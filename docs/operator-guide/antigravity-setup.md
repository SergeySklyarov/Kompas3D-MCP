# Подключение KompasMCP к Google Antigravity по ссылке на репозиторий

Поручение, которое можно скопировать агенту Antigravity вместе со ссылкой
`https://github.com/SergeySklyarov/Kompas3D-MCP`:

> Установи и подключи последнюю принятую версию KompasMCP из этого репозитория на этой
> Windows-машине; проверь зависимости, checksum и доступность инструментов; мои модели не изменяй.

Ниже то, что агент (или человек) делает по этому поручению. Собирать сервер не нужно: ставится
готовый пакет из GitHub Releases. Клонировать репозиторий тоже не требуется.

## Что нужно на машине

- Windows x64.
- Установленный и лицензированный **КОМПАС-3D v24 или v25 x64**, хотя бы раз запущенный этим
  пользователем (так он регистрируется для COM). Study-редакция v25 не проверена: часть функций
  может быть недоступна. Установщик КОМПАС не ставит и реестр не меняет.
- **.NET 10 Runtime x64** (`Microsoft.NETCore.App 10.x`). Подходит и .NET 10 Desktop Runtime x64,
  он включает этот runtime. Пакет не self-contained, поэтому runtime обязателен. **.NET SDK не
  нужен.** Скачать: https://dotnet.microsoft.com/download/dotnet/10.0
- Google Antigravity: приложение, CLI (`agy`) или IDE. Все они читают одну глобальную
  конфигурацию `%USERPROFILE%\.gemini\config\mcp_config.json` (`~/.gemini/config/mcp_config.json`);
  конфигурация рабочей папки (`<workspace>/.agents/mcp_config.json`) переопределяет её для одного
  проекта. Установщик пишет глобальную.

Источник по формату: <https://antigravity.google/docs/mcp> (прочитано 04.12.2026); подкоманды CLI -
<https://antigravity.google/docs/cli/reference> (прочитано 04.12.2026).

## Короткий путь: установщик из выпуска

Установщик `Install-KompasMcp.ps1` лежит в каждом выпуске рядом с ZIP. Он скачивается вместе с
`SHA256SUMS.txt`, сверяется по контрольной сумме и запускается как файл, а не через `iex`:

```powershell
$repo = "SergeySklyarov/Kompas3D-MCP"
$rel = Invoke-RestMethod "https://api.github.com/repos/$repo/releases/latest" -Headers @{ "User-Agent" = "KompasMCP" }
if ($rel.draft -or $rel.prerelease) { throw "это не стабильный выпуск" }
$dir = Join-Path $env:TEMP "KompasMCP-$($rel.tag_name)"
New-Item -ItemType Directory -Force -Path $dir | Out-Null
foreach ($name in "SHA256SUMS.txt", "Install-KompasMcp.ps1") {
    $asset = $rel.assets | Where-Object { $_.name -eq $name }
    Invoke-WebRequest $asset.browser_download_url -OutFile (Join-Path $dir $name) -UseBasicParsing
}
$want = ((Get-Content "$dir\SHA256SUMS.txt") -match "  Install-KompasMcp.ps1$").Split(" ")[0]
$got = (Get-FileHash "$dir\Install-KompasMcp.ps1" -Algorithm SHA256).Hash.ToLower()
if ($want -ne $got) { throw "контрольная сумма установщика не совпала" }
powershell -NoProfile -ExecutionPolicy Bypass -File "$dir\Install-KompasMcp.ps1" -RegisterAntigravity
```

`-ExecutionPolicy Bypass` действует только на этот запуск PowerShell и политику системы не меняет.
Каталог конфигурации Antigravity по умолчанию - `%USERPROFILE%\.gemini\config`; другой задаётся
ключом `-AntigravityHome "<каталог>"`.

Что делает установщик, по шагам (каждый печатает `[OK]` или `[FAIL]`):

1. **Зависимости.** Windows x64; `HKCR\KOMPAS.Application.5` и `LocalServer32` указывают на
   существующий `KOMPAS.Exe` версии 24 или 25; `Interop.Kompas6API5.dll` в установке КОМПАС;
   .NET 10 Runtime x64. Чего не хватает - называется, установка останавливается. Только проверка:
   `-CheckOnly`.
2. **Выпуск.** Последний стабильный выпуск из `releases/latest` (черновики и предварительные
   отвергаются) или явный `-Tag`.
3. **Контрольные суммы.** ZIP и манифест сверяются с `SHA256SUMS.txt` до распаковки. Пакет
   распаковывается в `%LOCALAPPDATA%\KompasMCP\versions\<тег>`; собственные сборки сверяются с
   хешами манифеста.
4. **Конфигурация.** `%LOCALAPPDATA%\KompasMCP\config\kompas-mcp.json` создаётся из шаблона пакета,
   только если его ещё нет. Запись - в `Документы\KompasMCP\sandbox`, экспорт - в
   `Документы\KompasMCP\export`. Свои модели передайте `-ReadOnlyRoot "<папка>"`: сервер будет их
   читать, но не писать.
5. **Самопроверка.** Host из каталога версии запускается по MCP stdio: `initialize`, `tools/list`
   (число инструментов сверяется с манифестом), `kompas_health`, `kompas_session_status`,
   `kompas_capabilities`. КОМПАС при этом не запускается.
6. **Регистрация в Antigravity** (`-RegisterAntigravity`). В `mcp_config.json` добавляется запись
   `mcpServers.kompas` с полями `command` и `args` (`--config <путь>`); другие серверы файла
   сохраняются. Перед записью делается копия `mcp_config.json.kompasmcp-<время>.bak`. Если запись
   `kompas` уже есть и ведёт не в эту установку, установщик останавливается: выберите другое имя
   (`-ServerName kompas-release`) или разрешите замену (`-ReplaceExistingEntry`). Повторная
   установка файл не меняет, если запись уже актуальна.

## Ручной путь

Те же шаги без установщика.

1. Скачать из выпуска `KompasMCP-<тег>-win-x64.zip`, `release-manifest.json`, `SHA256SUMS.txt`.
2. Сверить `Get-FileHash .\KompasMCP-<тег>-win-x64.zip -Algorithm SHA256` со строкой в
   `SHA256SUMS.txt`. Не совпало - не распаковывать.
3. Распаковать в отдельный каталог версии, например `%LOCALAPPDATA%\KompasMCP\versions\<тег>`.
   `KompasMcp.Host.exe` и `KompasMcp.Worker.exe` должны лежать рядом: Host берёт Worker из своего
   каталога.
4. Скопировать `config\kompas-mcp.example.json` в свой конфиг вне каталога версии и заменить пути на
   существующие каталоги этой машины. Комментарии `#` в JSON недопустимы.
5. Зарегистрировать сервер в Antigravity: либо через менеджер MCP (в CLI - команда `/mcp`, в
   приложении - **Customizations > Installed > MCP Servers**, в IDE - **... > MCP Servers >
   Manage MCP Servers**), либо правкой глобального файла
   `%USERPROFILE%\.gemini\config\mcp_config.json`:

```json
{
  "mcpServers": {
    "kompas": {
      "command": "C:\\Users\\<Пользователь>\\AppData\\Local\\KompasMCP\\versions\\<тег>\\KompasMcp.Host.exe",
      "args": [
        "--config",
        "C:\\Users\\<Пользователь>\\AppData\\Local\\KompasMCP\\config\\kompas-mcp.json"
      ]
    }
  }
}
```

Пути пишутся абсолютными: переменные окружения в JSON не раскрываются. Подставьте вместо
`<Пользователь>` и `<тег>` фактические значения, либо оставьте точку соединения
`%LOCALAPPDATA%\KompasMCP\current` (её создаёт установщик; при обновлении она переключается на новый
выпуск, и запись клиента менять не нужно). Поля `env`, `cwd`, `disabled` и `timeoutSeconds` у
stdio-сервера необязательны и здесь не пишутся: действуют значения по умолчанию, описанные ниже.

## Пределы Antigravity, существенные для KompasMCP

**Таймаут вызова инструмента.** По умолчанию Antigravity ждёт до 5 минут на подключение сервера и
список инструментов и до 3 минут на каждый вызов инструмента; вызов, не уложившийся в это время,
завершается ошибкой вида `MCP tool call to server "kompas" timed out after 3m0s`. Поле
`timeoutSeconds` в записи сервера заменяет ОБА срока: положительное значение - в секундах
(например, `600` - 10 минут на вызов), отрицательное (например, `-1`) отключает оба, `0` или
отсутствие поля оставляют значения по умолчанию.

**Что это значит для KompasMCP.** Мутация, не уложившаяся в синхронный бюджет `sync_budget_ms`
(по умолчанию 40 с), отвечает `status: running` и снимается из очереди, оставаясь внутри COM; повторный вызов с
ТЕМ ЖЕ `operation_id` - это опрос, а не вторая операция. Поэтому долгая работа обычно возвращает
ответ задолго до 3 минут. Один вызов всё же может их превысить: первый `kompas_connect` поднимает
КОМПАС (бюджет операции 120 с), `kompas_measure_gap` с большим `timeout_ms`, открытие, сохранение и
экспорт тяжёлой модели. Если такие вызовы нужны, добавьте в запись сервера `"timeoutSeconds": 600`;
уменьшать значение не стоит - оно же ограничивает время на подключение сервера.

**Подтверждение вызовов.** По умолчанию инструменты MCP, для которых нет правила, работают в режиме
**Ask**: каждый вызов требует подтверждения пользователя. Инструменты KompasMCP, меняющие модель,
не помечены как только читающие, поэтому подтверждение будет запрашиваться - это решение
пользователя, установщик правила не меняет. Разрешить конкретные инструменты или весь сервер можно
правилами политики `mcp(server/tool)`, `mcp(server/*)`, `mcp(*)`, если вы сами так решите.

**Загрузка инструментов.** По умолчанию инструменты загружаются лениво: схемы кэшируются на диск
(`~/.gemini/antigravity/mcp/<сервер>/` в приложении и IDE, `~/.gemini/antigravity-cli/mcp/<сервер>/`
в CLI). Если каталог недоступен для записи, Antigravity загружает все инструменты сервера сразу -
это его документированное поведение, а не ошибка установки.

## Подключение и проверка

1. Перезапустите Antigravity (в приложении и IDE) или начните новую сессию CLI: запись читается при
   старте сессии.
2. Убедитесь, что сервер виден: в CLI - `/mcp` (панель менеджера MCP), в приложении -
   **Customizations > Installed > MCP Servers**, в IDE - **... > MCP Servers**. Для разбора самого
   файла: `agy mcp` (подкоманды `add`, `remove`, `list`, `enable`, `disable`).
3. В новом чате попросите «вызови kompas_health и kompas_capabilities»: ответ несёт версию Host и
   список инструментов (в текущем выпуске их 14). Совпадение числа с `tools_count` манифеста и путь
   Host в ответе - доказательство, что запущена та установка.
4. КОМПАС для проверки подключения не нужен. Он запускается позже, первым `kompas_connect`
   (`mode: "launch"` поднимает свой экземпляр и не трогает уже открытый пользователем).

## Обновление и откат

- **Обновление:** тот же установщик без `-Tag`. Новый выпуск ложится в `versions\<новый тег>`, точка
  `current` переключается на него, запись в `mcp_config.json` не меняется. Сервер в клиенте
  заработает после перезапуска сессии.
- **Откат:** `Install-KompasMcp.ps1 -UseInstalled -Tag <прежний тег> -RegisterAntigravity`
  переключает ту же точку; либо восстановите `mcp_config.json` из копии
  `mcp_config.json.kompasmcp-<время>.bak`.
- Перед обновлением лучше закончить работу с моделями: незавершённая операция в журнале после
  перезапуска будет поднята как `OUTCOME_UNKNOWN`.

## Типовые ошибки

| Признак | Причина и что делать |
|---|---|
| `КОМПАС-3D не зарегистрирован для COM` | КОМПАС не установлен или ни разу не запускался этим пользователем. Установить КОМПАС-3D v24 или v25 x64 и запустить один раз. |
| `.NET 10 Runtime x64 не найден`, или Host пишет `You must install or update .NET` | Поставить .NET 10 Runtime x64 (или Desktop Runtime). SDK не нужен. |
| `SHA-256 не совпал` | Файл повреждён или подменён. Скачать заново; если повторяется, не ставить. |
| Сервер не появляется в списке | Проверить `%USERPROFILE%\.gemini\config\mcp_config.json`: объект `mcpServers`, имя `kompas`, абсолютные пути `command` и `args`. Перезапустить Antigravity. |
| Запись `kompas` уже есть | Это прежнее подключение. `-ServerName` для второго имени или `-ReplaceExistingEntry` с резервной копией. |
| `MCP tool call ... timed out after 3m0s` | Вызов дольше 3 минут. Добавить `"timeoutSeconds": 600` в запись сервера (или повторить вызов с тем же `operation_id`). |
| Каждый вызов просит подтверждение | Действует режим Ask по умолчанию. Разрешить нужные инструменты правилом `mcp(kompas/...)` в политике, если так решено. |
| `PATH_NOT_ALLOWED` при сохранении | Путь вне корней конфига. Сохранять в `sandbox`, экспортировать в `export`, свои модели добавить в `read_only_roots`. |
| `SESSION_BUSY` или сеанс занят | КОМПАС уже ведёт другой чат. `kompas_session_status` покажет владельца; передача сеанса: [session-handover.md](session-handover.md). |

## Что эта инструкция не обещает

- **Живого Antigravity на стенде нет.** Запись проверена по документации и разбором файла, в живом
  Antigravity не проверялась; клиентская приёмка в Antigravity не выполнялась.
- Контрольная сумма проверяет целостность скачанного файла относительно опубликованного списка, а не
  личность издателя: цифровой подписи у выпуска нет.
- Установщик не ставит КОМПАС, .NET и Antigravity, не пишет в реестр и не меняет правила
  подтверждения Antigravity.
- Конфигурация рабочей папки (`<workspace>/.agents/mcp_config.json`) установщиком не пишется: она
  относится к одному проекту и задаётся человеком.
