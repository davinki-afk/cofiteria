# SmallWeb Browser

Браузер Windows x86 на WinForms и .NET Framework 4.0. Открывает меню и текст Gopher, страницы Gemini и Spartan. В каждой вкладке своя история переходов. Кнопка «+» после последней вкладки открывает новую. Кнопка «×» на вкладке закрывает её. Звезда добавляет или удаляет закладку на время сеанса. Меню папки открывает закладки и домашнюю страницу. Ссылки открываются в новой вкладке по Ctrl+клику или средней кнопкой мыши. Ctrl+L переводит фокус в адресную строку, Ctrl+T открывает вкладку, Ctrl+W закрывает её.

## Запуск на Windows XP

Для рамки окна использована графика варианта Blue из темы **TangoXP** (Zoon / Zoontek). Встроенные PNG извлечены из `TangoXP.msstyles`. В метаданных темы указано «Creative commons».

Распакуйте `SmallWebBrowser-xp-x86.zip` в одну папку и запустите `SmallWebBrowser.exe`. Нужен установленный **.NET Framework 4.0**. Библиотеки `libssl-3.dll` и `libcrypto-3.dll` для Gemini лежат в архиве рядом с EXE.

### Примеры адресов

- `gemini://geminiprotocol.net/`
- `gopher://gopher.floodgap.com/`
- `spartan://spartan.mozz.us/`

По ссылкам HTTP и HTTPS браузер предлагает открыть системный браузер. Файлы можно сохранить через **Save file…**. Лимиты загрузки составляют 1 МиБ для текста и 16 МиБ для файлов. Для капсул, требующих клиентский сертификат Gemini, приложение показывает соответствующий статус.

## Gemini и сертификаты

Браузер передаёт имя сервера через SNI для DNS-адресов и согласует TLS 1.3 или 1.2 через OpenSSL. Он проверяет имя и срок действия сертификата и сохраняет SHA-256 отпечаток при первом подключении к каждому хосту и порту. Этот подход позволяет открывать капсулы с самоподписанными сертификатами.

При смене сертификата браузер блокирует запрос и показывает оба отпечатка и путь к файлу доверия. После независимой проверки нового отпечатка удалите указанный файл и откройте адрес заново. Файлы хранятся в папке `SmallWebBrowser\certificates` внутри локальных данных пользователя.

## Сборка

Откройте `SmallWebBrowser/SmallWebBrowser.csproj` в Visual Studio с поддержкой .NET Framework 4.0 или соберите проект через MSBuild.

```bat
msbuild SmallWebBrowser\SmallWebBrowser.csproj /p:Configuration=Release
```

Выходные файлы появятся в `SmallWebBrowser\bin\Release`. Для Gemini нужны две x86-библиотеки OpenSSL 3.5.9. Их можно скопировать из архива браузера или собрать самостоятельно. SHA-256 архива `openssl-3.5.9.tar.gz` равен `603f5602e2eef00d77fbd429d34dcd5822bb301757a1bc9cdb24c670f1eb859a`. [Исходный код OpenSSL 3.5.9](https://github.com/openssl/openssl/releases/tag/openssl-3.5.9)

На Linux используйте кросс-компилятор MinGW-w64 **i686 с MSVCRT**, Perl и GNU Make. Для Windows XP использован GCC 12 с MinGW-w64 10 из Debian 12.

```sh
tools/build-openssl-xp.sh /path/to/openssl-3.5.9 SmallWebBrowser/bin/Release
```

Реализация опирается на спецификации трёх протоколов. [Gemini](https://geminiprotocol.net/docs/protocol-specification.gmi) · [Gopher](https://www.rfc-editor.org/rfc/rfc1436) · [Spartan](https://github.com/michael-lazar/spartan/blob/main/public/specification.gmi)
