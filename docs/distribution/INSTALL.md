# KompasMCP: установка готового пакета

Этот архив - готовый сервер MCP для КОМПАС-3D v24 или v25 (Windows x64). Собирать ничего не нужно.

## Требования

- Windows x64.
- КОМПАС-3D v24 или v25 x64: установлен, лицензирован и хотя бы раз запущен этим пользователем (так он
  регистрируется для COM). Study-редакция v25 принимается, но не проверена: часть функций может быть
  недоступна. DLL и interop КОМПАСа в архив не входят, они берутся из вашей установки.
- .NET 10 Runtime x64 (`Microsoft.NETCore.App 10.x`) или .NET 10 Desktop Runtime x64.
  .NET SDK не нужен. https://dotnet.microsoft.com/download/dotnet/10.0

## Установка установщиком

Архив уже проверен по `SHA256SUMS.txt`? Тогда из распакованного каталога:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Install-KompasMcp.ps1 -RegisterCodex
```

Установщик сам скачает и проверит выпуск, создаст конфигурацию и запишет сервер в Codex с
резервной копией `config.toml`. Подробно, вместе с ручным путём, обновлением, откатом и
диагностикой: https://github.com/SergeySklyarov/Kompas3D-MCP/blob/main/docs/operator-guide/codex-setup.md

## Обновление

Тот же установщик, без `-Tag`: он ставит последний стабильный выпуск в `versions\<тег>` и
переключает на него точку соединения `<InstallRoot>\current`, на которую указывает запись клиента.
Поэтому запись клиента после обновления не меняется - в ней постоянный путь.

    Install-KompasMcp.ps1 -RegisterCodex

Новая версия заработает после перезапуска сервера в клиенте (в приложении - Restart, в IDE -
Restart extension; CLI подхватит сам в новой сессии). Работающий Host старой версии обновление не
трогает: он остаётся в своём каталоге `versions\<тег>` до перезапуска.

Откат на уже установленную версию - `-UseInstalled -Tag <тег>`: каталог сверяется с манифестом, и
переключается та же точка.

    Install-KompasMcp.ps1 -UseInstalled -Tag v0.10.0 -RegisterCodex

О доступном выпуске сервер сообщает сам: поле `update` в ответе `kompas_health` и одна строка в
`initialize.instructions`. Проверка идёт в фоне, не чаще раза в сутки, и выключается ключом
`update_check` или переменной `KOMPAS_MCP_UPDATE_CHECK=0`. Сервер ничего не скачивает и не ставит:
обновление запускает пользователь или агент с его согласия.

## Установка вручную

1. Распаковать архив в отдельный каталог версии. `KompasMcp.Host.exe` и `KompasMcp.Worker.exe`
   должны лежать рядом.
2. Скопировать `config\kompas-mcp.example.json` в свой файл вне каталога версии и указать
   существующие каталоги этой машины: `read_only_roots` (свои модели, только чтение),
   `writable_roots` (песочница), `export_roots`, пути журнала и логов.

   `writable_roots` - каталоги, куда сервер вправе писать: сохранение документа, экспорт
   черновиков. Вне их (и вне `export_roots`) запись отклоняется кодом `PATH_NOT_ALLOWED` до
   обращения в КОМПАС, а `read_only_roots` писать не разрешают вовсе. Чтобы сохранять прямо в
   папку проекта, добавьте в `writable_roots` корень этого проекта целиком, а не копируйте файлы
   из песочницы вручную:

   ```json
   {
     "writable_roots": [
       "D:\\проекты\\мой-проект"
     ]
   }
   ```

   Путь абсолютный, как в `config\kompas-mcp.example.json`, и сохраняется файл внутри каталога, а
   не сам каталог. То же значение можно задать переменной окружения (разделитель - `;`); она
   перекрывает список из файла:

   ```powershell
   $env:KOMPAS_MCP_WRITABLE_ROOTS = "D:\проекты\мой-проект;D:\проекты\песочница"
   ```

   Действующие корни видны в ответе `kompas_capabilities` (`read_only_roots`, `writable_roots`).
   Файл конфигурации читается при старте, поэтому после правки перезапустите Host в клиенте.
3. Подключить в MCP-клиенте stdio-сервер: команда `<каталог>\KompasMcp.Host.exe`, аргументы
   `--config <ваш конфиг>`. Для Codex блок `config.toml`:

   ```toml
   [mcp_servers.kompas]
   command = 'C:\путь\KompasMcp.Host.exe'
   args = ["--config", 'C:\путь\kompas-mcp.json']
   startup_timeout_sec = 30
   tool_timeout_sec = 300
   ```

4. Проверить из клиента: `kompas_health`, `kompas_capabilities`, затем
   `kompas_connect {"mode": "launch"}`.

## Подключение через каталог MCP (`.mcpb`)

В релизе рядом с архивом лежит пакет `kompas-mcp-<версия>-win-x64.mcpb`: та же поставка под
`server/` плюс `manifest.json`. Он нужен клиентам, которые подключают серверы из официального
каталога MCP (`registry.modelcontextprotocol.io`, запись `io.github.SergeySklyarov/kompas3d-mcp`).
Клиент спрашивает рабочий каталог и, если нужно, каталог своих моделей только для чтения, а затем
запускает `server\KompasMcp.Host.exe` без файла конфигурации. Требования те же: Windows x64,
лицензированный КОМПАС-3D v24 или v25 x64 и .NET 10 Runtime x64. Установщик и ручная настройка для этого
пути не нужны.

## Что в архиве

Host и Worker (framework-dependent, win-x64), собственные сборки и зависимости NuGet, `schemas\`
(JSON-схемы всех инструментов), `config\kompas-mcp.example.json`, этот файл, `Install-KompasMcp.ps1`,
`LICENSE.txt` (MIT или Apache-2.0 на выбор), `LICENSE-MIT.txt`, `LICENSE-APACHE.txt` и
`THIRD-PARTY-NOTICES.txt`. Пакет `.mcpb` в архив не входит: он лежит отдельным файлом релиза.

`SHA256SUMS.txt` проверяет целостность скачанного архива, а не личность издателя: цифровой подписи
у выпуска нет.
