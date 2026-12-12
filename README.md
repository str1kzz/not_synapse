# not_synapse

Портативный оверлей для Windows. Показывает заряд Razer Barracuda X Chroma и A4Tech Bloody через их USB-приёмники. Поддерживает общий оверлей, отдельные числовые значки в трее и управление звуком Barracuda.

## Скачать и запустить

1. Скачайте `PeripheralBatteryOverlay.exe` из [последнего выпуска](https://github.com/str1kzz/not_synapse/releases/latest).
2. Если оверлей уже запущен, выберите «Выход» в его меню трея.
3. Запустите скачанный EXE. Чтобы сохранить расположение значка в трее, замените прежний файл по тому же пути.

Начиная с 0.18.0 приложение проверяет выпуски в фоне. Установка подтверждается во вкладке **Настройки → Обновления**. Настройки и пресеты хранятся отдельно в `%LOCALAPPDATA%\PeripheralBatteryOverlay`.

Поддерживаются приёмники Razer `1532:0574`, Bloody `09DA:503E` и Bloody `09DA:5F45` ревизии `00D1`.

## Сборка

Запустите `powershell -File .\Build.ps1`. Скрипт использует компилятор .NET Framework из Windows и сохраняет приложение в `dist\PeripheralBatteryOverlay.exe`.

[HTML-макет обновлений](mockups/nocturne-updates.html)
