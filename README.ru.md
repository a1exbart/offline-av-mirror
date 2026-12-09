<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/banner-dark.svg">
  <source media="(prefers-color-scheme: light)" srcset="assets/banner-light.svg">
  <img alt="offline-av-mirror — Портативная GUI и CLI утилита для офлайн-зеркал Kaspersky и Dr.Web" src="assets/banner-light.svg" width="100%">
</picture>

<p>
  <a href="README.md">English</a> · <strong>Русский</strong>
</p>

<p>
  <a href="https://github.com/a1exbart/offline-av-mirror/releases"><img src="https://img.shields.io/github/v/release/a1exbart/offline-av-mirror?style=flat-square&color=1f6b3a&label=release" alt="Release"></a>
  <a href="https://github.com/a1exbart/offline-av-mirror/actions/workflows/ci.yml"><img src="https://img.shields.io/github/actions/workflow/status/a1exbart/offline-av-mirror/ci.yml?style=flat-square&color=1f6b3a&label=ci" alt="CI Status"></a>
  <a href="global.json"><img src="https://img.shields.io/badge/.NET-10%20LTS%20%7C%20C%23%2014-1f2229?style=flat-square" alt=".NET 10 LTS"></a>
  <a href="https://github.com/a1exbart/offline-av-mirror/releases"><img src="https://img.shields.io/badge/targets-win--x64%20%7C%20linux--x64-1f2229?style=flat-square" alt="Targets"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-Apache--2.0-1f6b3a?style=flat-square" alt="Apache-2.0 License"></a>
</p>

<p>
  <a href="#быстрый-старт">Быстрый старт</a> ·
  <a href="#интерфейс">CLI и GUI</a> ·
  <a href="#архитектура">Архитектура</a> ·
  <a href="#профили-и-замеры">Профили и замеры</a> ·
  <a href="#философия-и-границы">Границы</a> ·
  <a href="#проверка-подлинности-сборки">Проверка подписи</a> ·
  <a href="#документация-и-лицензия">Документация</a>
</p>

</div>

---

Скачивайте антивирусные базы **Kaspersky** (`KESL 12.2 / 12.4`, `KES Windows 12.8.0.505 / 12.12.0.522 AES-56` плюс расширяемый пул в `config/profiles.json`) и **Dr.Web** (Linux / Windows) на машине с интернетом, переносите их через воздушный зазор и обновляйте изолированные хосты штатным обновлением из папки.

Один самодостаточный файл (`~22 МБ` для Windows, ничего не нужно устанавливать) с графическим окном Avalonia и скриптовым CLI.

*(Kaspersky и Dr.Web — товарные знаки соответствующих правообладателей. Это независимая утилита с открытым исходным кодом, не связанная с вендорами.)*

## Быстрый старт

### Графическое окно (GUI)

Скачайте `offline-av-mirror-win-x64.exe` (или `offline-av-mirror-linux-x64`) из [GitHub Releases](https://github.com/a1exbart/offline-av-mirror/releases) и запустите без параметров:

- При первом запуске GUI на Windows программа сама создаст рядом подпапку `OfflineAvMirror/` (`config/`, `mirrors/`, `archives/`), аккуратно перенесёт туда `.exe` и откроется оттуда — все зеркала, профили и запомненный ключ Dr.Web всегда лежат в одном месте.
- Выберите **Kaspersky** или **Dr.Web**, отметьте нужные версии и нажмите **Скачать**. Кнопки **Пауза / Продолжить** и **Прервать (сохранить прогресс)** позволяют остановить загрузку в любой момент и докачать с места остановки.

### Консоль (CLI)

```console
# Посмотреть пул профилей Kaspersky и проверить живой CDN (без скачивания баз)
$ offline-av-mirror profiles list
$ offline-av-mirror download --vendor kaspersky --profile all --dry-run

# Скачать выбранные профили в mirrors/kaspersky/<id>/current/
$ offline-av-mirror download --vendor kaspersky --profile kesl-12.4 --profile kesw-12.12-aes56 --out /media/usb

# Объединить все выбранные профили в одно общее зеркало + упаковать архив с .sha256
$ offline-av-mirror download --vendor kaspersky --profile all --merge --archive --out /media/usb

# Выгрузить шаблон profiles.json для добавления или правки версий без пересборки
$ offline-av-mirror profiles export --out /media/usb/config/profiles.json

# Dr.Web (слотовый режим с докачкой и запоминанием ключа/зоны)
$ offline-av-mirror download --vendor drweb --line unix --resume --archive --out /media/usb

# Проверить или установить обновление с GitHub Releases (с проверкой SHA-256)
$ offline-av-mirror update --check
```

<details>
<summary><b>Справка по параметрам CLI и кодам возврата</b></summary>

| Параметр | Смысл |
| --- | --- |
| `--vendor kaspersky\|drweb` | Вендор (определяется автоматически при `--profile` или `--merge`) |
| `--profile ID` | Идентификатор профиля Kaspersky (можно передавать несколько раз или `all`) |
| `--merge` | Объединить выбранные профили в `mirrors/kaspersky/combined/current/` |
| `--profiles ФАЙЛ` | Свой `profiles.json` для добавления, настройки или отключения версий |
| `--dry-run` | Пройти XML-индексы Kaspersky и вывести состав без скачивания файлов |
| `--jobs N` | Количество параллельных потоков Kaspersky (по умолчанию `16`) |
| `--out КАТАЛОГ` | Рабочая папка / каталог вывода (по умолчанию — текущий) |
| `--key ФАЙЛ` | Лицензионный ключ Dr.Web (по умолчанию — сохранённый `config/drweb/drweb32.key` или `drweb32.key`) |
| `--zone ФАЙЛ` | Файл зоны Dr.Web (`zone.ini` / `drwzones.xml`) |
| `--line unix\|windows` | Линия Dr.Web, если `--zone` не задан (по умолчанию `unix`) |
| `--resume` | Сохранять чекпоинт `.stage/stage-state.json` для докачки Dr.Web |
| `--archive` | Упаковать готовое зеркало в `.tar.gz` / `.zip` с файлом `.sha256` |
| `--proxy ХОСТ:ПОРТ` | Ходить через HTTP-прокси |

Коды возврата: `0` — готово, `1` — ошибка, `2` — неверные параметры, `130` — прервано (прогресс сохранён в `.stage/` для Kaspersky и Dr.Web `--resume`). Переменная `OFFLINE_AV_MIRROR_LANG=ru` или `en` переопределяет язык.

</details>

---

## Интерфейс

### CLI (`profiles list` и живой `--dry-run`)

<img src="assets/cli-preview.svg" alt="Превью CLI offline-av-mirror: список профилей и dry-run" width="100%">

### Окно Avalonia GUI (Kaspersky / Dr.Web, пауза и докачка)

<img src="assets/gui-preview.svg" alt="Превью графического окна offline-av-mirror" width="100%">

---

## Архитектура

```mermaid
flowchart LR
    CDN["Зеркала вендоров\nKaspersky dnl-01..19 (16 потоков)\nDr.Web (X-DrWeb-Validate)"]
    STAGE["Рабочая зона .stage/\nАтомарная запись .part -> move\nstage-state.json + PauseController"]
    CACHE["Инкрементальный кэш\nHardlink / копия неизменных файлов\nиз current/ (2:DSKM2 > 1:DSKM > Date)"]
    CURRENT["Готовое зеркало current/\nАтомарный swap через current.prev\nВсегда консистентно"]
    AIRGAP["Перенос в air-gap\nПапка или .tar.gz/.zip + .sha256\nОфлайн-обновление KESL / KESW / Dr.Web"]

    CDN --> STAGE
    CACHE -.->|"0 байт по сети"| STAGE
    STAGE -->|"Prune + Проверка + Swap"| CURRENT
    CURRENT -->|"USB / Архив"| AIRGAP
```

### Структура рабочей папки `OfflineAvMirror/`

```text
OfflineAvMirror/
├── config/
│   ├── settings.json                   сохранённые настройки GUI
│   ├── profiles.json                   редактируемый пул версий Kaspersky
│   └── drweb/                          запомненный ключ и зоны (не попадают в зеркало/архив)
├── mirrors/
│   ├── kaspersky/
│   │   ├── kesl-12.2/current/          index/ + updates/ + updaters/
│   │   ├── kesl-12.4/current/
│   │   ├── kesw-12.8-aes56/current/
│   │   ├── kesw-12.12-aes56/current/
│   │   └── combined/current/           при включённом --merge
│   └── drweb/
│       ├── unix/current/vdb64/
│       └── windows/current/Dr.Web Update Mirror/
└── archives/                           опциональные .tar.gz / .zip + .sha256
```

---

## Профили и замеры

| Профиль / Линия | Продукт | Внутренняя версия в каталоге | Живой crawl CDN | Объём и особенности |
| --- | --- | --- | --- | --- |
| `kesl-12.2` | KESL 12.2 (Linux x64) | `KSLS 12.2.0.2412` | `119` XML + `5 839` файлов | `blst=True`, `msi=0`, только Linux x64 базы |
| `kesl-12.4` | KESL 12.4 (Linux x64) | `KSLS 12.4.0.1225` | `123` XML + `5 845` файлов | **`868 MiB`**, холодный `03:43`, повтор `00:04`, офлайн `BasesApplied` за `29s` |
| `kesw-12.8-aes56` | KES Windows 12.8.0.505 (AES-56) | `KES 21.20.8.505` | `197` XML + `12 126` файлов | `blst=True`, `msi=0` (MSI-апгрейды `KES11_CM56` выключены по умолчанию) |
| `kesw-12.12-aes56` | KES Windows 12.12.0.522 (AES-56) | `KES 21.24.8.522` | `197` XML + `12 127` файлов | `blst=True`, `msi=0` (MSI-апгрейды `KES11_CM56` выключены по умолчанию) |
| `combined` (`--merge`) | Все 4 профиля Kaspersky вместе | Общий `index/` + union `updates/` | `237` XML + `17 068` файлов | **−53% дублирования файлов** против раздельных папок |
| `drweb` (`unix` / `windows`) | Dr.Web Linux и Windows | `zone.ini` / `drwzones.xml` | По индексу зоны | SHA-256 и размер каждого файла, докачка через `.stage/` |

- **Размер бинарника:** `22 МБ` (`win-x64`, `PublishSingleFile` + `PublishTrimmed`, `OfflineAvMirror.Core` 100% trim/AOT-clean).
- **Применение на изолированной машине:**
  - **Kaspersky (KESL):** `kesl-control --set-settings 6 --add-source /путь/к/current && kesl-control --start-task 6`
  - **Kaspersky (KES Windows / KSC):** указать `mirrors/kaspersky/<профиль>/current/` как источник задачи обновления
  - **Dr.Web (Linux):** `drweb-ctl update --from /путь/к/mirrors/drweb/unix/current`
  - **Dr.Web (Windows):** указать папку `Dr.Web Update Mirror` в настройках обновления из папки

---

## Философия и границы

### Где утилита раскрывается лучше всего

- **Изолированные и сертифицированные контуры:** переносятся только проверенные антивирусные базы и чёрные списки — исполняемые файлы на целевых машинах не меняются (`KES11_CM56` MSI-апгрейды и Dr.Web `comps` отключены по умолчанию).
- **Нестабильные каналы и перенос на флешке:** каждый скачанный файл фиксируется в `.stage/stage-state.json`; папка `current/` обновляется атомарно только после полного завершения и очистки устаревших файлов.
- **Никакой установки:** один файл на Windows и Linux плюс редактируемый `config/profiles.json` для расширения пула версий.

### Осознанные ограничения (Non-Goals)

- **Не устанавливает и не настраивает антивирус:** программа только скачивает и проверяет файлы.
- **Без встроенных ключей и обхода лицензий:** публичные зеркала Kaspersky не требуют ключа; Dr.Web требует ваш действующий `drweb32.key` (запоминается локально в `config/drweb/`, никогда не пишется в логи, зеркала и архивы).
- **Ноль телеметрии:** никакой аналитики, фоновых служб и обращений к сторонним серверам.

---

## Проверка подлинности сборки

Каждый релиз на GitHub публикует `SHA256SUMS.txt`, keyless-подписи Sigstore Cosign (`.bundle`), SPDX-2.3 SBOM (`.spdx.json`) и GitHub SLSA Build Provenance:

```bash
# 1. Проверить контрольную сумму SHA-256
sha256sum -c SHA256SUMS.txt --ignore-missing

# 2. Проверить подпись Keyless Sigstore Cosign (OIDC)
cosign verify-blob \
  --bundle offline-av-mirror-linux-x64.bundle \
  --certificate-identity-regexp '^https://github\.com/a1exbart/offline-av-mirror/\.github/workflows/ci\.yml@refs/(tags/v.*|heads/main)$' \
  --certificate-oidc-issuer 'https://token.actions.githubusercontent.com' \
  offline-av-mirror-linux-x64

# 3. Проверить GitHub SLSA Build Provenance
gh attestation verify offline-av-mirror-linux-x64 --repo a1exbart/offline-av-mirror
```

---

## Документация и лицензия

- **Спецификации протоколов:** [Протокол зеркал Kaspersky](docs/kaspersky-protocol.md) · [Протокол зеркал Dr.Web](docs/protocol.md)
- **Контекст для AI-агентов:** [llms.txt](llms.txt) · [Agent Skill](skills/offline-av-mirror/SKILL.md)
- **Безопасность и вклад:** [SECURITY.md](SECURITY.md) · [CONTRIBUTING.md](CONTRIBUTING.md) · [CHANGELOG.md](CHANGELOG.md) · [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md)

```bash
task check   # dotnet format --verify-no-changes + Release-сборка + xUnit-тесты
```

Распространяется по лицензии [Apache-2.0](LICENSE). См. также [NOTICE](NOTICE).
