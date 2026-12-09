# План подготовки к релизу и улучшений RadioNavigation

**Создан:** 2026-12-03  
**Обновлён:** 2026-12-07 (добавлены результаты полного аудита качества мода)  
**Статус:** Открыт (инженерная база `ALL GREEN`: `359` `.cs` / `83 252` LOC, `2026/2026` xUnit, `76/76` анализаторов, `PVS-Studio` `0`, `SourceCheck` PASS; релизный пакет `275.58 МБ`, требуются зачистка ассетов, локализация, настройки и кросс-лодочная приёмка).  
**Назначение:** Единый чеклист доведения мода до чистого публичного релиза (Steam Workshop / автономный архив) и дальнейшего развития: закрытие блокеров упаковки, локализации, UX, живой приёмки и архитектурного техдолга. Подробная спецификация нового и недостающего игрового функционала (`F1–F36`) — в [FEATURE_ROADMAP.md](FEATURE_ROADMAP.md).

---

## 0. Сводка этапов

| Этап | Приоритет | Содержание | Статус |
|---|---|---|---|
| **R1. Зачистка продакшн-кода** | P0 (Блокер) | Удаление `CPlathExistingCharacterPrototype` и конфликта `F9`, гейтинг лог-спама (`488` `Debug.Log*`), политика отладочных хоткеев, исправление `J1942 → 1926.0`, изоляция `14` `*Probe*.cs` из релизной сборки | `PARTIAL` (R1.1, R1.2, R1.4 `DONE`) |
| **R2. Чистая упаковка и бандлы** | P0 (Блокер) | Очистка `Bundles/testui` (`112.51 МБ`), ревизия веса `CPlath` (`89.01 МБ`), `T3PLLa38` (`41.37 МБ`) и `Books` (`19.83 МБ`, убрать мёртвый `cover_normal.png`), `Tools/pack-release.ps1`, обновление `Manifest.json`, коммит правок и чистка `artifacts/` (`30.9 ГБ`) | `PARTIAL` (R2.2 `DONE`) |
| **R3. Локализация, UX и 3D-книга** | P1 (Высокий) | Локализация RU+EN+DE секстанта/бланка/радио, внутриигровое меню настроек и гейтинг `DebugTools`, per-boat калибровка/LRU/тесты 3D-книги `DeskBookRig` | `PARTIAL` (R3.2 `DONE`, часть R3.1 `DONE`) |
| **R4. Живая предрелизная приёмка** | P1 (Высокий) | Живая проверка аудио WWR/Sonne, Солнца/Луны, `T3PLLa38`+`Funkpeil`+`DeskBookRig` на `IID`/`VIIC`/`VIIC-41`, `CPlath` animated (`live_game_acceptance`), наружной рамки (`D6`), камеры радиорубки (`D9`), люка, ластика карты и FPS течений (`OC-051`/`OC-052`) | `TODO` |
| **R5. Полировка и релизный срез** | P2 (Средний) | Актуализация `README.md` и `DOCS.md`, опциональный рефакторинг RNG в `Atmosphere.Apply` (`F71`), проверка теней `Desk (2)` (`D7`), финальный `Tools/gates.ps1` и тег релиза | `TODO` |
| **R6. Развитие и архитектурная устойчивость** | P2 (Средний) | Вторая 3D-книга на штурманский стол ЦП (астронавигация / F-Tafel), расщепление монолитов `>800 LOC`, централизация `240` reflection-вызовов в `ReflectionContract`, обнуление `92` записей `roslynator-baseline.txt` | `TODO` |

---

## R1. Зачистка продакшн-кода (P0 — Блокеры)

### R1.1. Удалить/отключить `CPlathExistingCharacterPrototype` и устранить конфликт `F9`
- **Проблема:** `Source/UI/SextantController.cs` (строки 171–172) безусловно вешает `CPlathExistingCharacterPrototype` в `Application.isPlaying`. Прототип (`Source/UI/CPlathExistingCharacterPrototype.cs`, строки 44–60) перехватывает `F9` и 10 служебных клавиш (`,`, `.`, `;`, `'`, `PgUp/PgDn`, `Ins/Del`, `Home/End`), подменяя FPP-руки/тело персонажа. Клавиша `F9` напрямую конфликтует с переключением триггера осциллографа (`Source/UI/RadioOscilloscopeOverlay.cs`, строка 171).
- **Что сделать:**
  - [x] Убрать автоматическое добавление `CPlathExistingCharacterPrototype` из `SextantController.cs` (и удалить класс либо изолировать его вне сборки прода).
  - [x] Проверить, что ни одна клавиша прототипа больше не перехватывается в рантайме.
- **Критерий приёмки:** `Select-String "CPlathExistingCharacterPrototype" Source\` пуст (или прототип выключен), нажатие `F9` не затрагивает FPP-тело персонажа.

### R1.2. Заглушить безусловный спам в `Player.log`
- **Проблема:**
  - `Source/Logic/SonneController.cs` (строки 268–273) пишет `[RadioNav][POSITION]` каждые 10 секунд без проверки `RadioNavDiagnostics.IsVerboseLogEnabled()`.
  - `Source/Logic/CurrentRuntimeAdapter.cs` (строка 457) периодически пишет `[RadioNav][CURRENT] active: full=...` в обычный лог.
  - По аудиту 2026-12-07 в `Source/` остаётся **488** вызовов `Debug.Log*` (крупнейшие источники: `RadioDFStopControllerPatch.cs` — 26, `ModBootstrapper.cs` — 22, `LighthousePlacer.Placement.cs` — 20, `StarSkyPhase0Probe.cs` — 20).
- **Что сделать:**
  - [x] Закрыть периодические логи `[RadioNav][POSITION]` и `[RadioNav][CURRENT] active` проверкой `RadioNavDiagnostics.IsVerboseLogEnabled()`.
  - [ ] Проверить остальные `Debug.Log` в `Update`/`FixedUpdate` циклах и при старте на отсутствие лишнего шума в дефолтном режиме.
- **Критерий приёмки:** За 5 минут обычного плавания `Player.log` не получает повторяющихся записей от `RadioNavigation` при выключенном `RadioNav.VerboseLog`.

### R1.3. Определить политику отладочных хоткеев (`F7`/`F8`/`F9`/`F10` и др.)
- **Проблема:** Хоткеи и `PlayerPrefs`/консольные флаги (`F7` хронометр в `ChronometerOverlayHandler.cs`, `F8`/`F9`/`F10`/`[`/`]` осциллограф в `RadioOscilloscopeOverlay.cs`, `Shift+Y` векторы течений в `MapCurrentVectorsDriver.cs`, `Shift+Z` созвездия в `ConstellationMesh.cs`, `rn_currents`, `RadioNav.TrueCelestialScale`) не разделены на «пользовательские фичи» и «инструменты разработчика». В `README.md` `F8` ещё и упоминается как этап приёмки течений.
- **Что сделать:**
  - [ ] Спрятать отладочные инструменты (`F7` хронометр, `F8`/`F9`/`F10`/`[`/`]` осциллограф) за пользовательской настройкой `DebugTools` (по умолчанию `off`, см. `R3.3`) либо задокументировать выбранные фичи в справке и `README.md`.
  - [ ] Проверить отсутствие конфликтов между всеми 65 ссылками `KeyCode.*` в `Source/` и штатными клавишами UBOAT (`knowledge/inventory/game-hotkeys.md`).

### R1.4. Исправить фактическую ошибку эпохи каталога в `SextantHelpPanel`
- **Проблема:** `Source/UI/SextantHelpPanel.cs` (строка 47) указывает `каталог J1942`, тогда как фактическая эпоха каталога — `1926.0` (зафиксировано в `README.md` и `SEXTANT_PLAN.md`).
- **Что сделать:**
  - [x] Обновить строку в `SextantHelpPanel.cs` на `1926.0` (одновременно с локализацией R3.1).

### R1.5. Изолировать dev-пробы (`14` `*Probe*.cs`) из релизной поставки
- **Проблема (аудит 2026-12-07):** В `Source/` лежит **14** отладочных файлов `*Probe*.cs` (~4 800 строк: `WindProbeRuntime.cs` 813, `SextantProbe.cs` 569, `MapProbe.cs` 528, `SternspreizPipProbeEffect.cs` 514, `SextantController.Probes.cs` 505, `SextantAimProbe.cs` 373, `RadioDirectionFinderController.ProxyAndProbes.cs` 308, `StarSkyPhase0Probe.cs` 251, `SkyMaterialProbe.cs` 234, `RadioNavProbe.cs` 220, `LighthouseHeightProbe.cs` 192, `RadioNavProbeJson.cs` 133, `LighthouseCoastProbe.cs` 100, `SextantCameraProbe.cs` 31). Игра компилирует их через Roslyn на каждом запуске у конечного игрока; часть из них регистрирует dev-команды `DevConsole` (`rn_lighthouse_height`, `rn_lighthouse_landprobe`).
- **Что сделать:**
  - [ ] Разделить чисто разработческие пробы (перенести в `Source/DevProbes/` с исключением на упаковке в `Tools/pack-release.ps1` и/или гейтингом компиляции) и реально нужные рантайму модули (`SternspreizPipProbeEffect`, `SextantAimProbe`).
  - [ ] Проверить, что `Tools/pack-release.ps1` собирает самодостаточный `Source/`, компилируемый игрой без ошибок.

---

## R2. Чистая упаковка и бандлы (P0 — Блокеры)

### R2.1. Пересобрать `Bundles/testui` без балласта (~−90–100 МБ)
- **Проблема:** В `Bundles/testui` (**112.51 МБ**, порог предупреждения `pack-release.ps1` — `30 МБ`) по `Bundles/testui.manifest` попали неиспользуемые и исходные файлы:
  - `main.mp4`, `MainVideo.prefab`;
  - исходники GIMP `.xcf` (`panel.xcf`, `текстуракирпича_albedo.xcf`);
  - удалённая 2D-радиопанель (`Radio.prefab`, `panel.png`, `RadioZone1..5.png`, `ciferblat.png`, `spinner.png`, `tumbler.png`, `cursor.png`);
  - дубль маяка (`Маяк.fbx` дублирует 10 мешей `lighthouse.fbx`) и `Astronomical observations logbook.pdf` (проверить, используется ли в коде).
- **Что сделать:**
  - [ ] Вынести неиспользуемые ассеты из AssetBundle-тега в Unity-проекте и пересобрать бандл (цель: `~10–20 МБ`).
  - [ ] Проверить `Tools/BundleCheck.py` и запуск в игре (иконки карты, маяки, окуляр/шейдеры секстанта, звёздное небо).
  - [ ] Убрать неиспользуемые отладочные файлы данных из репозиторного `Source/Data/` (`LeuchtfeuerExcluded.json`, `LeuchtfeuerLandProbe.csv` — перенести в `docs/` или `Dev/`; в `pack-release.ps1` они уже исключены).

### R2.2. Скрипт сборки чистого релизного дистрибутива (`Tools/pack-release.ps1`)
- **Проблема:** Рабочая папка мода содержит ~33.2 ГБ разработческих каталогов (`artifacts/` **30.9 ГБ**, `.supermemory` + `.supermemory.upgrade-backups` **1.19 ГБ**, `graphify-out/` **1.08 ГБ**, `Dev/`, `docs/`, `Tools/`, `.git/`). Ручное копирование или прямая загрузка папки в Workshop чреваты утечкой мусора.
- **Что сделать:**
  - [x] Написать `Tools/pack-release.ps1`, собирающий чистую папку `artifacts/release/RadioNavigation/` только с рантайм-файлами (`Manifest.json`, `Source/`, `Bundles/`, `CPlath/`, `T3PLLa38/`, `Books/*/compiled/`, `README.md`; сейчас `463` файла / `275.58 МБ`).
  - [ ] Проверить, что игра компилирует и запускает мод из этой чистой папки без `Dev/`, `artifacts/` и корневой `radionavigation.dll`.
  - [ ] Очистить устаревшие прогоны в локальном `artifacts/` (`30.9 ГБ`).

### R2.3. Финализировать `Manifest.json`, метаданные Workshop и git-состояние
- **Проблема:** В `Manifest.json` стоит `"author": "testui"`, версия `"2.1"` не отражает масштаб изменений (3D `T3PLLa38`, `Funkpeil`, `CPlath`, течения ORA-20C, 3D-книга `M.Dv. Nr. 906`), нет структурированного EN+RU описания и превью для Steam Workshop; на `main` 15 незакоммиченных путей (3D-книга, фикс выхода из DF, правка ширины тултипа).
- **Что сделать:**
  - [ ] Обновить `author`, `version` (например `3.0`), `description` в `Manifest.json`.
  - [ ] Подготовить превью-изображение и описание для Steam Workshop (EN + RU).
  - [ ] Зафиксировать накопленные изменения логичными коммитами в git.

### R2.4. Оптимизация веса `CPlath`, `T3PLLa38` и `Books` (~−50–70 МБ)
- **Проблема (аудит 2026-12-07):** Помимо `Bundles/testui` (`112.51 МБ`), тяжёлые ассеты дают ещё `150.2 МБ`:
  - `CPlath/`: **89.01 МБ** (`cplath_animated` `77.03 МБ` + `cplath_sextant` `11.98 МБ`).
  - `T3PLLa38/`: **41.37 МБ** (`t3plla38` `37.71 МБ` + текстуры `Funkpeil/` `3.66 МБ`).
  - `Books/`: **19.83 МБ** (`60` `.jpg` = `19.00 МБ` + неиспользуемый `Books/elektra-sonne/compiled/cover_normal.png` `0.60 МБ`, который больше не биндится в `DeskBookRig.cs` после отказа от сырого PNG `_BumpMap`).
- **Что сделать:**
  - [ ] Провести ревизию текстур/сжатия (`DXT1`/`DXT5`, макс. разрешение, дубликаты) в `CPlath/cplath_animated` (цель: `−40..55 МБ`) и `T3PLLa38/t3plla38`.
  - [x] Убрать генерацию и упаковку мёртвого `cover_normal.png` в `Tools/build_books.py` и `Books/elektra-sonne/compiled/` (2026-12-08: заменён рабочими картами `cover_*_normal.png` (DXT5nm) и `cover_*_metgloss.png` из `Tools/build_cover_pbr.py`; они добавляют ~8.8 МБ к `Books/`).
  - [ ] Подобрать оптимальное разрешение/качество JPG страниц в `Tools/build_books.py` (`19.0 МБ` → `~8–11 МБ` без потери читаемости таблиц и схем).

---

## R3. Локализация, UX и полировка 3D-книги (P1 — Высокий)

### R3.1. Полная локализация (RU + EN + DE) интерфейса секстанта, бланка и радио
- **Проблема (аудит 2026-12-07):** Полная поддержка RU+EN+DE есть только в `StationTooltipText.cs`, `DeskBookRig.cs`, `DeskBookActionBar.cs`, `BookModelMath.cs`. В остальных файлах — русский хардкод или нет DE:
  - **Только RU (0 веток EN/DE):**
    - [ ] `Source/UI/SightBookText.cs` (`255` строк) и `Source/UI/SightBookFixText.cs` (`50` строк)
    - [ ] `Source/UI/RadioOscilloscopeOverlay.cs` (`10` строк — если остаётся в проде)
    - [ ] `Source/Logic/T3PLLa38DfMath.cs` (`7` строк)
    - [ ] `Source/UI/FixCardComposer.cs` (`5`), `Source/Logic/AimOffsetFormat.cs` (`5`), `Source/UI/SextantWorksheet.cs` (`4`), `Source/UI/CPlathPointerGeometry.cs` (`4`)
  - **Только RU + EN (добавить DE и свести к общему резолверу языка):**
    - [x] `Source/UI/SextantHelpPanel.cs` (EN+RU готовы, включая правку `1926.0`)
    - [x] `Source/UI/SextantBodiesReadout.cs`, `Source/Logic/CurrentRouteNoticeText.cs`, `Source/Logic/ForecastLineText.cs`, `Source/UI/CurrentRouteEtaHud.cs` (EN+RU готовы)
    - [ ] `Source/UI/RadioDFHelpPanel.cs`, `Source/Logic/T3PLLa38ControlMath.cs`, `Source/Logic/T3PLLa38ElectricsMath.cs`, `Source/Logic/RadioBearingLopPlot.cs`, `Source/Logic/WindCompass.cs` (проверить EN-покрытие и довести DE)
- **Критерий приёмки:** При переключении языка UBOAT на English или German ни один экран/тултип/файл книги расчётов мода не содержит кириллицы (кроме пользовательских имён), используется общий резолвер языка мода.

### R3.2. Внутриигровая шпаргалка по `T3PLLa38` и пеленгации `Funkpeil`
- **Проблема:** Глубокая механика приёмника (`Peilen` ↔ `Seite`, обязательное открытие верхней крышки антенного ввода для полной кардиоиды, оптимумы `Regler Seite` по диапазонам `I–V`, роль `Rückkopplung` для АМ vs CW, клавиша `P` для прокладки LOP) неочевидна в игре без внешнего руководства.
- **Что сделать:**
  - [x] Добавить компактную переключаемую справку/подсказку на рабочем месте радиопеленгатора (EN + RU, клавиша `H`, `Source/UI/RadioDFHelpPanel.cs`) с алгоритмом пеленгации, устранения неоднозначности 180° (`CoverTopAntenna` + `Seite` + таблица оптимумов `I:6, II:10, III:13, IV:16, V:18`), настройкой АМ/CW и горячими клавишами.
  - [x] Дополнить тултип `Seite / Peilen` короткой подсказкой, если при переключении в `Seite` закрыта крышка антенного ввода (`CoverTopAntenna`).
  - [x] Добавить интерактивную 3D-книгу-наставление `M.Dv. Nr. 906` (`Elektra-Sonne и T3PLLa38`, DE/RU/EN) на столе радиорубки (`Source/UI/DeskBookRig.cs`, `Source/UI/DeskBookActionBar.cs`).

### R3.3. Внутриигровое окно настроек мода
- **Проблема (аудит 2026-12-07):** `69` параметров конфигурации размазаны по `PlayerPrefs`, `DevConsole` (`rn_currents`, `rn_current_vectors`) и `RADIONAV_*` env-переменным. У мода нет UI-панели настроек, поэтому обычный игрок не может управлять модулями и клавишами.
- **Что сделать:**
  - [ ] Добавить компактную панель настроек мода (в меню паузы или по единой клавише/кнопке): вкл/выкл течений и векторов на карте, созвездий, реального масштаба Солнца/Луны, языка наставлений (Auto / DE / RU / EN), флага `DebugTools` (`F7` хронометр, `F8–F10` осциллограф) и переназначения базовых хоткеев.
  - [ ] Синхронизировать панель с существующими ключами `PlayerPrefs` (без потери обратной совместимости с консольными командами и env-переопределениями).

### R3.4. Кросс-лодочная калибровка и полировка 3D-книги (`DeskBookRig`)
- **Проблема (аудит 2026-12-07):**
  - `Source/UI/DeskBookRig.cs` (строки 147–154) размещает книгу единым жёстким смещением (`-0.36 м` закрыта / `-0.47 м` открыта влево от `Funkpeil`) для всех модификаций лодок без учёта ширины стола (риск клиппинга/свисания на узком столе `Type II` и на `Type VII`).
  - `pageTexCache` держит в VRAM все открытые страницы в несжатом `RGBA32` + mipmaps до уничтожения объекта (до 20 текстур одновременно).
  - Переключение закрытого и открытого корешка (`closedSpineGo`/`openSpineGo`) происходит жёстким `SetActive` на `coverT = 0.25f` (`DeskBookRig.cs`, строки 775–776).
  - `Source/UI/BookMeshBuilder.cs` (562 строки) не имеет офлайн юнит-тестов геометрии (обход треугольников, нормали, UV).
- **Что сделать:**
  - [ ] Ввести per-boat конфиг посадки книги (`Type IIA/IID`, `Type VIIB/VIIC/VIIC-41`, `Type IXC`) по аналогии с `T3StubCutoutBoxes`.
  - [ ] Заменить безлимитный `pageTexCache` на LRU-кэш (`4–6` активных/соседних страниц) с явным `Object.Destroy` вытесняемых текстур.
  - [ ] Сделать плавную деформацию/переход корешка без визуального скачка на `coverT = 0.25f`.
  - [ ] Добавить офлайн-тесты в `Dev/Tests/DeskBookTests.cs` на `BookMeshBuilder` (знак нормалей, левосторонний обход Unity, границы UV, отсутствие вырожденных треугольников).

---

## R4. Живая предрелизная приёмка в UBOAT (P1 — Высокий)

### R4.1. Проверка свежих правок радиоэфира и небесных тел
- [ ] **Эфир WWR / Radio Paris (182 кГц) и BBC (200 кГц):** после перезапуска игры убедиться вживую (и по осциллографу/захвату), что при `Q = 20..200` нет протечки морзянки Sonne, шум придавливается несущей, а музыка слышна сопоставимо с маяками; проверить приём Sonne (Quimper/Bushmills), морских CW-маяков и `Peilen`/`Seite`.
- [ ] **Электрика/отказы T3PLLa38:** прослушать перекал/недокал накала `H`, размыкание `Post_Erde`, полный цикл обслуживания батарей в море (`Cap_Battery`).
- [ ] **Размеры Солнца и Луны (вариант A):** проверить дневную и ночную Луну, Солнце на рассвете/закате и в облаках, точность нижнего края в окуляре секстанта.

### R4.2. Проверка неподтверждённых модификаций лодок и камеры (`T3PLLA38_PLAN` D4–D6, D9)
- [ ] Прогнать установку `T3PLLa38` + `Funkpeil` + 3D-книги `DeskBookRig` (закрытая, в руках, открытая на столе, листание без клиппинга), посадку/выход (`Esc`), захват штурвала и работу наружной рамки на **`Type IIA`/`Type IID`**, **`Type VIIC`**, **`Type VIIC/41`**.
- [ ] Перепроверить анимацию уборки наружной рамки (`D6`) на `Type VIIB` и остальных модификациях.
- [ ] Проверить сложные переходы камеры из радиорубки (`D9`: карта, приборы, тревога, смена персонажа).

### R4.3. Закрытие открытых хвостов секстанта, `CPlath`, карты и течений
- [ ] **`CPlath` animated:** провести и зафиксировать живую приёмку (`CPlath/.animated-owned.json` сейчас `"live_game_acceptance": false`).
- [ ] **Секстант (`SEXTANT_PLAN`):** обычный ручной проход через люк на мостик и обратно (проверка `insideBoat`), визуальная приёмка звёзд/PSF на чистом ночном небе.
- [ ] **Карта (`MAP_MARKERS_PLAN`):** подтвердить или исправить поведение нативного ластика / `Delete` для `RadioNav` FIX/LOP-точек и фигур.
- [ ] **Течения (`OCEAN_CURRENTS_PLAN`):** замер FPS (`OC-051`, `OC-052`, цель ≥ 60 FPS на среднем ПК в конвое/бою) и проверка непрерывности позиции/скорости при переходе дальних групп в сцену и обратно.

---

## R5. Полировка и финальный релизный срез (P2 — Средний)

- [ ] Обновить `README.md` (счётчики тестов `2026+`, описание 3D-книги `M.Dv. Nr. 906`, `RadioDFHelpPanel`, `CPlath`, масштаба Солнца/Луны, политики осциллографа `F8`, актуальный раздел по `T3PLLa38`/`Seite`, реальный автор вместо `testui`).
- [ ] Синхронизировать `gate-snapshot` и статусы в `DOCS.md`.
- [ ] *(Опционально)* Проверить отбрасывание тени скрытым фартуком `Desk (2)` (`D7`) и рассмотреть замену `System.Random` на быстрый LCG в `Atmosphere.Apply` (`F71`) с повторным прослушиванием.
- [ ] Выполнить финальный прогон `Tools/gates.ps1 -Parallel` (**ALL GREEN**), `RadioNavigation.Analyzers.Tests` (**PASS**), `graphify update .` и собрать релизный пакет через `Tools/pack-release.ps1`.
- [ ] Поставить релизный git-тег.

---

## R6. Развитие и архитектурная устойчивость (P2 — Пост-релиз / параллельно)

### R6.1. Вторая 3D-книга на штурманский стол ЦП (Астронавигация / F-Tafel)
- **Идея:** Переиспользовать конвейер `DeskBookRig` + `DeskBookActionBar` + `Tools/build_books.py` для осязаемого наставления по астронавигации (секстант, F-Tafel, выбор светил, бегущая обсервация, таблицы поправок) на штурманском столе в ЦП (DE / RU / EN) вместо громоздкой текстовой шпаргалки.
- **Что сделать:**
  - [ ] Обобщить `DeskBookRig` под произвольный `bookId` и точку крепления (`ChartTable` в ЦП для `Type II`/`VII`/`IX`).
  - [ ] Собрать контент `Books/astronav-ftafel/` (DE/RU/EN) и подключить к `Tools/build_books.py` и `Tools/pack-release.ps1`.

### R6.2. Расщепление крупных монолитов (`>800 LOC`)
- **Проблема (аудит 2026-12-07):** Крупнейшие не-дата файлы кода усложняют ревью и локальные правки:
  - `Source/UI/DeskBookRig.cs` (`1040` LOC) → разбить на построитель рига / контроллер ввода / кэш текстур;
  - `Source/Logic/BookModelMath.cs` (`1016` LOC) → разбить на состояние навигации / геометрию перелистывания / панорамирование в руках;
  - `Source/Logic/FunkpeilCompassRig.cs` (`952` LOC), `Source/UI/NavMapMarkerBase.cs` (`938` LOC), `Source/Logic/RadioDFStopControllerPatch.cs` (`871` LOC), `Source/Logic/SextantRunningFix.cs` (`833` LOC), `Source/UI/SextantWorksheet.cs` (`819` LOC).
- **Что сделать:**
  - [ ] Провести поэтапное разбиение (сначала `DeskBookRig` + `BookModelMath`, затем `RadioDFStopControllerPatch` + `NavMapMarkerBase`) при неизменном зелёном `Tools/gates.ps1`.

### R6.3. Устойчивость к патчам UBOAT и закрытие техдолга статанализа
- **Проблема (аудит 2026-12-07):**
  - В `Source/` **240** reflection-вызовов `GetMethod`/`GetField`/`GetProperty`/`GetConstructor` (лидеры: `RadioDFStopControllerPatch.cs` — 44, `CurrentBallisticsAdapter.cs` — 35, `RadioDirectionFinderInstaller.cs` — 22).
  - В `Dev/Analysis/roslynator-baseline.txt` накоплены **92** legacy-диагностики (`41 RCS1146`, `22 RCS1213`, `9 RCS1129`, `7 RCS1169`, `6 RCS1128`, `6 RCS1221`, `1 RCS1173`).
  - В `Source/UI/NavMapMarkerBase.cs` (`L238`, `L273`) и `Source/UI/StationMapOverlay.cs` (`L48`) сохраняется `FindObjectOfType` fallback в ветке `Update()`.
- **Что сделать:**
  - [ ] Централизовать критичные строковые reflection-контракты в единый реестр и добавить их проверку в `RadioNavigation.SourceCheck` (мгновенное обнаружение поломки после обновлений UBOAT).
  - [ ] Обнулить `Dev/Analysis/roslynator-baseline.txt` (`92` → `0`) и убрать `FindObjectOfType` fallback из `Update()` в `NavMapMarkerBase` / `StationMapOverlay` (перевести на событийную подписку или одноразовое кэширование по смене сцены).
