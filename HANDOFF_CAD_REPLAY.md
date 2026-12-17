# CadReplay: быстрое введение в курс дела

> Файл создан 2026-12-15 как точка передачи контекста. **Обновлён 2026-12-17** по сверке с
> кодом HEAD (`main`, коммит `c32efca`): Слои 2–4 и §3.7 реализованы, отладочный UI удалён.
> Актуальное состояние кода Cad-слоя (логгер живой сессии, образ рецепта, provenance, реплей
> в SolidWorks) и что осталось сделать. Итоговый статус имитационного обучения — в
> `isida\ТЗ VELUM CADOPS-реплей.md` (ревизия 6.4); этот файл — только про Velum-сторону и реплей.

## 1. Что это и где

- **ТЗ:** `velum_tz_cadops_replay.md` (в корне `isida`, ревизия 6.3) + `ТЗ VELUM CADOPS-реплей.md`
  (ревизия 6.4 — имитационное обучение; актуальный статус и фазы B–G — там). Слой 4 — реплей
  Cad-лога (`velum.cadlog/1.0`) через SolidWorks API.
- **Чистое ядро (без COM):** `ReactiveCore\Cad\`
  - `CadLogModels.cs` — модели лога (`CadSketchPoint`, `CadSketchSegment`, `CadSketchConstraint`,
    `CadSketchDimension`, `CadSketchDsl`, `CadFingerprint`, `CadSessionHeader`, `CadLogRecord`).
  - `CadLogParser.cs` — парсер JSONL (`velum.cadlog/1.0`, `DateParseHandling.None`).
  - `CadSketchContourRules.cs`, `CadTokenCatalog.cs`, `CadReplayOutcome.cs`, `CadReplayPlan.cs`,
    `CadReplayResultsLog.cs` (`replay_results.jsonl` в `%ProgramData%\VELUM\CadSessions\`).
  - `CadReplayGeometryRules.cs` — чистые правила геометрии (плоскости, единицы, направления,
    точка постановки размера, вырожденность отрезка).
  - **Слой 2 (логгер живой сессии):** `CadSessionCapture.cs` (COM-съём операций по событиям
    `PartDoc`, финальный обход дерева фич, `fingerprint_after`), `CadSessionLogWriter.cs`
    (писатель JSONL), `CadSessionLogRules.cs` (чистые правила лога).
  - **§3.7 (образ рецепта + provenance):** `CadProvenanceRegistry.cs` (реестр сессий по
    `tokenSequence`), `CadSessionImageService.cs` (создание образа рецепта через `CreateRecipeImage`
    движка + запись эпизода, дедуп по `imageId` в заголовке лога), `CadSessionImageRules.cs`
    (чистые правила: `episode_skipped`, санитизация `Params`).
- **COM-обвязка:** `ReactiveCore\Cad\CadReplayEngine.cs` (`SldWorks`, `NewDocument`, `SelectByID2`,
  `InsertSketch`, `CreateLine`, `SketchAddConstraints`, `AddDimension`, `FeatureExtrusion2`,
  `FeatureCut3`, `GetMassProperties2`, `GetPartBox`).
- **UI — УДАЛЁН (коммит `c32efca`, 2026-12-16).** Кнопка **CadReplay** на панели задач,
  `VelumCadReplayQuickRun.cs` (158 строк) и `VelumCadSessionCaptureHost.cs` (338 строк) стёрты,
  правки убраны из `VelumAgentTaskPane.cs`/`.Designer.cs`, `velum.csproj` и справки. **Сейчас у
  Cad-слоя нет продакшн-точки входа** — остались библиотека `ReactiveCore\Cad\` и тесты. Восстановление
  хоста/кнопки — это фаза B ревизии 6.4 (см. §5).
- **Тесты:** `tests\Cad*Tests.cs` (net8.0, `EnableDefaultCompileItems=false`, чистые классы
  линкуются из `ReactiveCore\Cad\`). Фикстура лога — `tests\CadFixtures\cad_session_static.jsonl`.
  Cad-тестов сейчас **108** (`CadLogParser`, `CadReplayGeometryRules`, `CadReplayOutcome`,
  `CadReplayPlan`, `CadSessionImageRules`, `CadSessionLogWriter`, `CadSketchContourRules`,
  `CadTokenCatalog`).
- **Сборка:** `./tools/Build-Velum.ps1 Debug` (MSBuild, не `dotnet build`; csproj не SDK-style —
  новые файлы регистрируются вручную в `velum.csproj`).
- **Тесты:** `dotnet test tests\Velum.ReactiveCore.Tests.csproj` — весь набор зелёный (на момент
  ревизии 6.3 было 948/948; после Слоёв 2–4 и §3.7 — больше, точное число смотреть прогоном).

## 2. Что уже проверено на живом SolidWorks

Подтверждено ручными прогонами (шаги `seq 1`–`seq 2` фикстуры проходят):

1. **Выбор плоскости.** `SelectByID2` принимает только `Feature.Name` фичи `RefPlane`
   (`GetTypeName2() == "RefPlane"`, ordinal front=0/top=1/right=2), а не `"*Front Plane"`.
   В русской SolidWorks имя локализовано («Спереди»). Случай 97 / E155.
2. **Ограничения.** `ISketchRelationManager.AddRelation` роняет SolidWorks
   (`AccessViolationException`) и на массиве, и на одиночном сегменте. Работает штатная команда
   `IModelDoc2.SketchAddConstraints("sgHORIZONTAL2D" / "sgVERTICAL2D")` по выделенному сегменту.
   Случай 98 / E156–E157.
3. **Диалог ввода размера.** Системная опция `swInputDimValOnCreate` (id 10) отключается только
   через `ISldWorks.SetUserPreferenceToggle(10, false)` (не `IModelDoc2`), с восстановлением в
   `finally`. Случай 100 / E159.
4. **Размеры и выдавливание.** `dim1`/`dim2` проставляются, бобышка 40×25×10 строится
   (`curVol=10000` в DXF-гейте), `dof_ok=true` на `seq 1`, `seq 2` (`feature.extrude`) проходит.

Применённые приёмы (сохранены в коде и в ТЗ §3.3):

- `SketchManager.AddToDB = true` + `DisplayWhenAdded = false` на время рисования, восстановление
  в `finally` — обход UI-конвейера и авто-привязок.
- Точка постановки размера смещается от размерируемой линии на `DimensionPlacementOffsetMeters`
  (5 мм) перпендикулярно; направление — `swSmartDimensionDirection_e` (Right=0, Up=1).
- `distance` между концами отрезка размерируется как `length` этого отрезка
  (`TryFindSegmentForPoints`); иначе — `TryCreateDimension` по двум точкам.
- Порядок создания размера: `IModelDocExtension.AddDimension` → `AddDimension2` →
  `AddHorizontalDimension2`/`AddVerticalDimension2` (`TryCreateDisplayDimension`).
- `ClearSelection2(true)` перед **каждым** `CreateLine` (SolidWorks оставляет сегмент выделенным,
  на выделенной сущности `CreateLine` возвращает `null`).
- Вход в эскиз только при `SketchManager.ActiveSketch == null`; `EditRebuild3()` — только после
  выхода из эскиза.
- `FullyDefineSketch` — не механизм реплея (строит свою, не детерминированную схему размеров),
  только отладочный инструмент.

## 3. Открытая проблема — ЗАКРЫТА (случай 104 / E165, 2026-12-15) — ГЕЙТ СЛОЯ 4 ПРОЙДЕН

**Живой прогон 11 (2026-12-15 21:43):** `seq_failed=0`, `verdict=ok`, `fingerprint_ok=true`,
`max_rel_err` нулевые (масса/объём/габариты), `closed_contour_ok=true`; DXF-гейт даёт `curVol=9200`
(10000 − вырез 20×10×4 мм). Гейт Слоя 4 (§6.1 ТЗ) закрыт. Штатный способ прогонов на момент прогона
— кнопка **CadReplay** на панели задач; **позже UI удалён** (коммит `c32efca`, см. §1 и §5).

Корень: `TryCut` передавал в `FeatureCut3` направление как для бобышки (`Dir=false`, `Flip` по
полю `dir` лога). Дефолт направления у выреза **противоположен** нормали эскиза («The default
direction for cut operations is opposite the sketch normal»), поэтому `dir:"normal"` для выреза
требует `Dir=true`; иначе вырез уходил в пустое пространство и API возвращала `null` при
неизменном `curVol=10000`. Дополнительно: `Flip` у `FeatureCut3` означает «снимать материал
снаружи профиля», направлением не является. Исправление: `CadReplayGeometryRules.ResolveBossDirection`
/ `ResolveCutDirection` / `ResolveFeatureFlip` + использование в `TryExtrude`/`TryCut`. Тест:
`CadReplayGeometryRulesTests.ResolveDirection_CutIsMirrorOfBoss`. Тесты 951/951,
`tools\Build-Velum.ps1 Debug` → EXIT=0.

### 3.1. Предыдущий слой — случай 103 / E164 (ЗАКРЫТ, живая проверка подтвердила выбор профиля)

Прогон 10 подтвердил: профиль выбирается верно (`эскиз: name=Эскиз2, Select2=ok`), но `FeatureCut3`
по-прежнему возвращала `null` при `curVol=10000` — то есть корень 103 был неполным, за неверным
профилем маскировалось инверсное направление (см. §3). Правка 103 остаётся в силе: именно её
диагностика (`TrySelectLastSketch` с именем/типом профиля и хвостовой фичи) дала данные прогона 10.

### 3.2. Предыдущий слой — случай 102 / E163 (ЗАКРЫТ, живая проверка пройдена)

Корень: `CadReplayEngine.TrySelectLastSketch` выбирала профиль признака позиционно —
`doc.FeatureByPositionReverse(0)` (хвост дерева). Пока тела нет, хвостом идёт последний эскиз
(поэтому `seq 2` проходил), но после построения бобышки в хвосте оказывается папка тел, а не
эскиз → `FeatureCut3` получала неверный профиль и возвращала `null` без исключения; результат
`Select2` не проверялся. Исправление: обход `FirstFeature`/`GetNextFeature` с отбором последней
фичи `GetTypeName2() == "ProfileFeature"` (`CadReplayGeometryRules.SketchTypeName`), проверка
`Select2`, диагностика в лог (`TryCut`/`TryExtrude` рапортуют имя/тип профиля и хвостовую фичу).
Тест: факт `SketchTypeName == "ProfileFeature"` в `CadReplayGeometryRulesTests`. Тесты 949/949,
`tools\Build-Velum.ps1 Debug` → EXIT=0. **Осталось:** живой прогон (ожидается `seq 4`,
`curVol` 10000 → 8000 и сверка отпечатка) — на момент этой записи кнопкой «CadReplay», затем
удалённой (см. §1).

### 3.1. Предыдущий слой — случай 102 / E163 (ЗАКРЫТ, живая проверка пройдена)

Корень: `CadLogParser.ReadDouble` читала координаты через `ReadDoubleInvariant(token.ToString())`, а
`JValue.ToString()` форматирует число по `CurrentCulture` — при ru-RU `7.5` → `"7,5"`, инвариантный
парсер не берёт и возвращает `0`. Поэтому `p2`/`p3` приходили с Y=0 и `l2` становился вырожденным;
целые координаты (`seq 1`: 0/40/25) читались верно. Исправление: числовые токены разбираются через
`token.Value<double>()`. Тест: `CadLogParserTests.Parse_FractionalPointCoords_AreReadUnderRussianCulture`.
Живой прогон 2026-12-15 20:47: `seq 3` (второй эскиз, прямоугольник 10..30 × 7.5..17.5) проходит,
падение сместилось на `seq 4` (см. §3).

### 3.3. История правки случая 103 (сохранена как контекст)

Корень: `CadReplayEngine.TrySelectLastSketch` выбирала профиль признака позиционно —
`doc.FeatureByPositionReverse(0)` (хвост дерева). Пока тела нет, хвостом идёт последний эскиз
(поэтому `seq 2` проходил), но после построения бобышки в хвосте оказывается папка тел, а не
эскиз → `FeatureCut3` получала неверный профиль и возвращала `null` без исключения; результат
`Select2` не проверялся. Исправление: обход `FirstFeature`/`GetNextFeature` с отбором последней
фичи `GetTypeName2() == "ProfileFeature"` (`CadReplayGeometryRules.SketchTypeName`), проверка
`Select2`, диагностика в лог. Тест: факт `SketchTypeName == "ProfileFeature"` в
`CadReplayGeometryRulesTests`.

История разбора (сохранена как контекст):

Живой прогон доходит до `seq 3` (второй эскиз `sk_002`, прямоугольник (10,7.5)–(30,17.5)) и падал:

```
seq 3: отрезок 'l2' вырожден (начало совпадает с концом: (30, 0))
verdict=sw_error, seq_failed=3, dof_ok=false, closed_contour_ok=true
```

Сообщение печатает `start` в мм: X=30 совпадает, **Y=0 вместо 7.5** — значит в `pointCoords["p2"]`
Y ≈ 0 (и, судя по срабатыванию проверки, у `p3` тоже ≈ 0).

При этом обе копии фикстуры (`isida\tests\CadFixtures\cad_session_static.jsonl` и
`velum\tests\CadFixtures\cad_session_static.jsonl`) дают `l2` = `p2(30,7.5) → p3(30,17.5)`,
то есть не вырожден; `CadLogParser.ParseSketch` / `ReadDouble` и построение `pointCoords`
в `CadReplayEngine.TryBuildSketch` по коду выглядят корректно. Противоречие не объяснено.

**Гипотезы, проверять в этом порядке:**

1. В реально выбранном в диалоге файле `seq 3` другие координаты (например `xy:[30,0]` или
   `xy:[30]`). Сверить содержимое выбранного файла с фикстурой.
2. SolidWorks загрузил **старую** `velum.dll` (установленную/зарегистрированную копию, а не из
   `bin\Debug`). Сверить путь и дату загруженной сборки против времени последней записи
   `replay_results.jsonl`.
3. Дефект в самом шаге/плане: убедиться, что `TryBuildSketch` получает `step.Record.Sketch`
   именно шага `seq 3`, а не предыдущего эскиза.

**Что сделать после исправления:** выполнено — расширена диагностика (`FormatMillimeters` для `start`/`end`,
координаты в мм), добавлен регрессионный тест, заведён **случай 102 / эвристика E163** в
`DEBUG_CASEBOOK_3.md` (+ строка в указателе) и запись в `DEBUG_CASEBOOK_REVISION.md`; сборка и тесты
зелёные. Остался только живой прогон.

## 4. Про закрытие документа в конце

В `CadReplayEngine.Replay` блок `finally` вызывает `CloseDocument(doc)` — документ реплея
закрывается **без сохранения**, итог показывается в MessageBox уже после закрытия. Это
соответствует ТЗ §4. Если нужен остающийся результат — это отдельное изменение поведения
(опция «не закрывать документ» / сохранение копии `.SLDPRT` / показ отчёта до закрытия);
в ТЗ не заложено, требует явного решения.

## 5. Незавершённое (актуально на 2026-12-17)

**Сделано (реализовано и покрыто тестами, но без продакшн-точки входа):**
- **Гейт Слоя 4** (ТЗ §6.1) — **пройден 2026-12-15** (прогон 11: `verdict=ok`, `fingerprint_ok=true`,
  `curVol` 10000 → 9200; см. §3).
- **Слой 2 (логгер живой сессии)** — `CadSessionCapture` + `CadSessionLogWriter` + `CadSessionLogRules`;
  финальный обход дерева фич и распознавание вытяжки/выреза по типу фичи (коммиты `ca40fa4`,
  `0e3e3a6`, `1012632`, случаи 110–114).
- **§3.7 (образ рецепта + provenance)** — `CadProvenanceRegistry` + `CadSessionImageService`
  (`CreateRecipeImage` в isida + `SaveNewEpisode` + дедуп по `imageId` в `session_header`,
  `episode_skipped`; санитизация `Params` — случай 109/E170). Коммиты `a15ef2a`, `cf8dd6d`.
- **Слой 3, библиотека** — `CadTokenCatalog` (8 токенов CadOps + токенизация сессии),
  ре-индексация по `tokenSequence` в `CadProvenanceRegistry`.

**Не сделано / требует решения:**
- ~~**Продакшн-точки входа нет**~~ — **закрыто фазой B (2026-12-17):** хост capture восстановлен,
  терминаторы R7 и провод токенов в `SensorySystem.CadOpsChannel` работают под `TeachingSwitch`.
- ~~**Продакшн-вызов реплея** (`CadReplayEngine`)~~ — **закрыто фазой F (2026-12-17):** слайс-режим
  `CadReplayEngine.ReplaySlice`, документ-реплей живёт между звеньями, диспатч звена —
  `CadReplayChainRunner` из `RecipeDispatcher`. **Живой гейт приёмки F не выполнен** (нужен SolidWorks).
- **Слой 5 (`CadDreamMode` / внутренний ОР-сон)** — исключён из MVP решением D3 ревизии 6.4;
  остаётся фаза G (провайдер гипотез для `ThinkingCyclesSystem`).
- ~~**Остаток контура имитационного обучения** (`IsChainExecutionLocked`, слайс-режим
  `CadReplayEngine`, `SetTitle2`-маркер R14)~~ — **фаза F сделана (2026-12-17)**; подробности ниже.
- **Персистентность данных обучения при закрытии SolidWorks** (случай 117 / E178) — цепочки,
  автоматизмы и образы CadOps теперь сохраняются в точке сборки, но **остальные контуры**
  (эпизодическая память, образы вне CadOps) по-прежнему пишутся только из `IsidaContext.Dispose`,
  который при закрытии SW не вызывается. Требуется решение: явная выгрузка движка по команде хоста
  до закрытия документа. Для фазы F не блокер (цепочка уже на диске), для сохранности базы — да.
  - **Фаза C (isida, 2026-12-17) — сделана по ТЗ R6 (вариант Г' с `ChannelId`), сборка 0/0, тесты 884/884:**
    `PerceptionImage.ChannelId` (int, 6-е поле формата, fallback 0=Legacy для старых файлов) +
    `PerceptionChannel` (Legacy=0/Verbal=1/CadOps=2); параметр `channelId` в `AddPerceptionImage`;
    учёт канала в `IsArePerceptionImage`/`PerceptionImagesEqual`; `FileValidator` — колонка `ChannelId`
    + валидатор разрешает 6 полей; `PerceptionImagesSystem.RemoveImagesByChannel(channelId)`
    (channel-scoped cleanup, R3); `SensorySystem.OnCadOpsPhrasesCleared` больше не no-op — удаляет
    образы `ChannelId=CadOps`. Тесты: `ClearCadOpsChannel_RemovesOnlyCadOpsChannelImages` (R3),
    `CadOpsTokenBridge_PushesTokens_AndCreatesCadOpChannelImage` (провод, R6/Q9).
    _Примечание:_ первоначальная реализация фазы C использовала fallback-вариант Б
    (`CadOpPatternIdList`); переработана на `ChannelId` (вариант Г' по ТЗ) до начала фазы B,
    т.к. цепочки/реплей (фазы D) опираются на `PhraseIdList`+`ChannelId`, а не на параллельный список.
  - **Ядро фазы B (провод токенов, 2026-12-17) — готово, сборка isida 0/0 + velum 0 ошибок, тесты 884/884:**
    `AppGlobalState.TeachingSwitch` (независимый флаг R4; `TeachingMode`/mood-привязка не тронуты —
    CAD-гейт смотрит на `TeachingSwitch`, а не на настроение); `ReactiveCore\Cad\CadOpsTokenBridge.cs`
    (velum): `PushTokens` (токены → `ProcessWord`/`ProcessPhrase` в авторитарном режиме канала) +
    `CreateCadOpImage` (`AddPerceptionImage` с `PhraseIdList=[узел CadOpPhrases]`, `ChannelId=CadOps`).
    Зарегистрирован в `velum.csproj`. Интеграционный тест провода — в isida-тестах (живой движок).
  - **Velum-хост фазы B (2026-12-17) — восстановлен и собран (velum 0 ошибок, 0 предупреждений):**
    `Common\Cad\VelumCadSessionCaptureHost.cs` (восстановлен из `1012632`, зарегистрирован в
    `velum.csproj`): при остановке сессии метод `BridgeTokensToEngine` вводит токены CadOps-сессии
    в канал (`CadLogParser`→`CadLogTokenizer.TokenizeSession`→`CadOpsTokenBridge.PushTokens`→
    `CreateCadOpImage`) **под гейтом `AppGlobalState.TeachingSwitch`** (R4/R6/Q9); авторитарный режим
    канала выставляется на время пуша и восстанавливается; проверка `SensorySystem/PerceptionImagesSystem.IsInitialized`.
    Управление — флажок «Авторитарная запись» на панели задач (см. «Точка запуска сессии» ниже);
    чекбокс в `VelumProjectSettingsForm` и `VelumAppConfig.CadTeachingSwitch` удалены.
  - **Терминаторы сессии R7 (2026-12-17) — готовы, velum 0 ошибок:** `ResolveSessionTerminator`
    (опрос на такте таймера): выкл. `TeachingSwitch` / закрытие документа сессии
    (`CadSessionCapture.IsSessionDocumentOpen`) / таймаут неактивности (60 тактов ≈ 60 с,
    счётчики `_idleTicks`/`_lastOperationCount` сбрасываются при `Start`); программные точки
    входа `StopByReset` («сброс» — обязательный терминатор) и `StopByOperatorCommand`
    («команда оператора»). Перегрузка `Stop(owner, reason)`: при `owner == null`
    (авто-остановка по терминатору) итог только в лог, MessageBox не показывается.
  - **Точка запуска сессии (2026-12-17, решение пользователя) — существующий флажок
    «Авторитарная запись» пульта (`VelumAgentTaskPane._chkVerbalAuthoritative`), без кнопки
    и без чекбокса в настройках:** `ApplyAuthoritativeModesFromPanel` дополнительно выставляет
    `AppGlobalState.TeachingSwitch = v` и вызывает `VelumCadSessionCaptureHost.SyncWithTeachingSwitch(this)`:
    включён и сессии нет → старт на потоке UI SolidWorks через `RunOnTaskPaneUiThread`
    (при недоступном SW — только лог); выключен → запущенная сессия останавливается сразу
    с терминатором «выключение авторитарного обучения» (итог только в лог). Чекбокс
    `_chkCadTeachingSwitch` из `VelumProjectSettingsForm` и настройка `VelumAppConfig.CadTeachingSwitch`
    УДАЛЕНЫ (единственный источник управления — флажок пульта); `VelumAgentRuntimePreferences.ApplyFromVelumConfig`
    больше не перезаписывает `TeachingSwitch` из конфига (иначе перезагрузка движка сбрасывала бы
    флажок пульта). Справка: `docs\help\forms\agent-taskpane.html`.
    **Гейт приёмки B** («нарисованная деталь даёт токены в `CadOpPhrases` и сессию в реестре»)
**пройден живым прогоном 2026-12-17 12:46** (сессия `s_20261217_0645`): лог даёт
`CadOps-токены: пуш 8 токенов в канал CadOps` → `CadOps-образ: imageId=214 (узел=8)`,
`Образ рецепта: imageId=215`, `Операций записано: 4`, терминатор — «выключение авторитарного
обучения». `episode_skipped (stage_below_4)` — ожидаемое поведение для стадии 2.
Попутно исправлено: итог `StopSession` собирался после `StopOnUiThread`, и `LogPath` (пустеющий
вместе с закрытым writer'ом) попадал в сообщение пустым — снимок итога (`logPath`,
`operationsWritten`, `isDirty`, `errors`) теперь берётся **до** остановки.
  - **Фаза D (мост «вердикт → assessment», 2026-12-17) — сделана по ТЗ R10/R12:**
    isida: `ActiveAutomatizmChain.StartAutomatizmId` (заполняется в `StartAutomatizmChain` из
    `AutomatizmChain.StartAutomatizmId`), `AutomatismExecutionService.TryApplyChainAssessment(automatizmId,
    assessment)` — пишет `LastEvaluation` активного звена **до** таймаута (отклоняет вердикт чужого
    автоматизма, нормализует знак к ±1/0); `AutomatismResultTracker.NotifyMotorCompletedWithAssessment`
    + `SetAutomatismExecutionService` (связка в `IsidaEngine` после шага 35 — без `*.Instance` в
    логике движка). velum: `CadReplayOutcome.ToAssessment(verdict)` — `ok → +1`,
    `fingerprint_mismatch → −1`, сбои исполнения (контур/API/исключение) → `0`.
    Тесты: `AutomatizmChainAssessmentTests` (isida, живой движок) — вердикт двигает `Usefulness`
    звена вместо стадийного дефолта; без вердикта по таймауту применяется дефолт стадии 2 (0);
    вердикт чужого автоматизма отклоняется (R15). Итог: isida 887/887, velum 981/981, сборки 0 ошибок.
    _Точка вызова в velum появится в фазе F_ — продакшн-реплей пока не запускается.
  - **Фаза E (конструктор цепочек, 2026-12-17) — сделана по ТЗ R8–R11, сборки 0 ошибок, тесты isida 895/895, velum 987/987:**
    - **R8 (isida):** `VerbalSensorChannel.ResolvePrimaryIds(List<string>)` — резолв токенов дельты
      в узлы дерева слов без порога распознавания (разбор идёт по записанным данным, а не по
      наблюдению среды); токен вне словаря первичников регистрируется в песочнице, но в результат
      не попадает (дельта из него не собирается). Провод `CadOpsTokenBridge.PushTokens` (velum)
      переведён на порядок R8: `ResolvePrimaryIds` → `ProcessPhrase` → `phraseId` (цикл `ProcessWord`
      убран — он зависел от авторитарного режима и терял токены вне дерева).
    - **R11 (isida):** `AutomatizmSystem.CreateShiftAutomatizm(phraseId, actionsImageId, evolutionStage)` —
      ветка привязки `2000000 + phraseId` (согласовано с классификацией `BranchID` движка),
      `CreateNewAutomatizm(..., role: Shift)` с `checkUnicum: false` (повторный разбор сессии
      должен давать новый сдвиг), роль/полезность/надёжность — через `GetInitialUsefulness(Shift, stage)`
      / `GetInitialCount`; гейты: `phraseId <= 0`, `actionsImageId <= 0`, стадия < 2.
    - **R9/R10 (velum):** `ReactiveCore\Cad\CadChainSegmentationRules.cs` — чистые правила сегментации
      (граница — `cad.sketch.create` или фича на чужой эскиз; самодостаточность — эскиз + хотя бы
      одна фича на нём, D12) + `Slice` для провалидирования плана звена штатным `CadReplayPlanner`;
      `ReactiveCore\Cad\CadChainBuilder.cs` — обвязка: сегменты → рецепты дельт (`CreateRecipeImage`
      с `sessionId`/`token_sequence`/`fingerprint`) → `CreateShiftAutomatizm` → `AddAutomatizmChain`
      → линейные связи → `ValidateChain` → `AttachChainToAutomatizm`. Невалидный сегмент (план не
      строится) в звено не попадает — причина в `Skipped`.
    - **Точка входа (velum):** `VelumCadSessionCaptureHost.BuildChainsFromSession` — после образа
      сессии, под тем же гейтом `_teachingEnabledAtStart`; итог сборки (`chainId`, число звеньев,
      старт-автоматизм, валидность, пропущенные сегменты) добавляется в диалог и лог.
    - **Найденный дефект движка (исправлен):** `AutomatizmChainsSystem.ValidateChain` сверял
      `ActionsImageId` звена с ID **автоматизма** (`GetAllAutomatizms().Any(a => a.ID == link.ActionsImageId)`) —
      это разные пространства ID, поэтому валидация проваливалась почти всегда (гейт фазы E был
      недостижим). Теперь проверяется существование образа действия (`DoesActionsImageExist`).
    - **Найденное ограничение (учтено в конструкторе):** `AddAutomatizmChain` со списком звеньев
      не связывает их последовательно (`SuccessNextLink` остаётся 0 — каждое звено «конечное»),
      поэтому `CadChainBuilder` проставляет линейность отдельным проходом через `UpdateChainLink`.
      Без этого `ValidateChain` формально проходит, но исполнение не пойдёт дальше первого звена.
    - Тесты: isida `CadOpsChainBuilderTests` (9 тестов — `ResolvePrimaryIds`, `CreateShiftAutomatizm`
      включая гейты, сборка цепочки с валидностью по `ValidateChain`, отбраковка несуществующего
      образа, регресс второй точки корня в `UpdateChainLink`); velum `CadChainSegmentationRulesTests`
      (6 тестов — сегментация фикстуры на два сегмента, хвост без фичи, фича на чужой эскиз, слайс
      и его план реплея, пустые входы).
    - **Гейт приёмки E пройден живым прогоном 2026-12-17 15:50–15:51** (сессия `s_20261217_0950`,
      сценарий «треугольник + вытяжка → новый эскиз + вырез»): `Цепочка: chainId=1, звеньев=2,
      старт-автоматизм=56, валидна=True`; в логе два сдвига — `Id=56` (фраза 4, образ 221) и
      `Id=57` (фраза 10, образ 222), пропущенных сегментов 0.
    - **Найденный живым прогоном дефект (исправлен, коммит `690e417`):** тот же корень случая 57
      во **второй** точке — `AutomatizmChainsSystem.UpdateChainLink` тоже сверял `ActionsImageId`
      звена с ID автоматизма. Связь не блокировалась (цепочка осталась валидной), но на каждой
      линейной связи выдавалось `звено 1 — Автоматизм с ID 221 не существует`. Теперь проверяется
      `DoesActionsImageExist`, регресс — `UpdateChainLink_WithExistingImage_DoesNotWarn` (isida 896/896).
    - **Потеря данных при закрытии SolidWorks (исправлено, случай 117 / E178):** прогон показал,
      что `AutomatizmChains.dat` / `automatizm.dat` / `action_images.dat` не обновляются — сохранение
      живёт только в `IsidaContext.Dispose`, а `OnDisconnect` надстройки при закрытии SW не вызывается
      (в логе нет строки первичной выгрузки). **Тот же корень у деревьев слов/фраз канала**
      (`SensorTree`/`SensorSandbox` пишут только из `Dispose`): `CadOpPhrases.dat` не содержал узла 10,
      на который ссылался сдвиг `Id=57`, — цепочка указывала бы на фразу, которой после перезапуска нет.
      Исправление: isida `VerbalSensorChannel.Save()` + `CadChainBuilder.PersistCreatedData` сохраняет
      канал → цепочки → автоматизмы → образы сразу в точке сборки; замечания (в т.ч. отказ записи)
      печатаются в итоговом окне как `Замечания: …`. Тест: `CadOpsChannel_Save_WritesPhraseToDisk`
      (isida 897/897), velum 987/987. **Живой повторный прогон с осмотром файлов не выполнен.**
  - **Фаза F (исполнение цепочек + slice-режим, 2026-12-17) — код готов, сборки 0 ошибок,
    тесты isida 900/900, velum 995/995; живой гейт приёмки не выполнен (нужен SolidWorks):**
    - **R10 (isida):** `Psychic\Automatism\CadOpsLinkContract.cs` — публичный контракт `Params`
      звена (`session_id`, `seq_from`, `seq_to`, `fingerprint_after`, `token_sequence`):
      `IsCadLinkParams`, `TryResolve`, `BuildLinkParams` (санитизация `;`→`,` — формат `Params`
      использует `;` как разделитель без экранирования). `ActionsImagesSystem.CreateDeltaRecipeImage`
      — образ звена (без моторных действий и фраз, носитель данных — только `Params`).
      `CadChainBuilder` (velum) переведён на него: дублирующая санитизация убрана.
    - **R10 (isida, исполнение):** `AutomatizmExecutionGate.CanAutoExecute` и
      `AutomatismExecutionService.ExecuteChainLink` распознают звено по `Params` образа
      (`CadOpsLinkContract.IsCadLinkParams`) и разрешают запуск без рецепта/фраз; `ApplyAction`
      переносит `Params` образа в активное действие — движок CAD-семантику не знает.
      Активное звено помечается `ActiveAutomatizmChain.IsCadExecution`.
    - **R15 (isida):** при `AppGlobalState.IsNewConditions` цепочка в режиме исполнения
      (`IsCadExecution`) не прерывается сменой условий; окно ожидания вердикта хоста не
      закрывается стадийным дефолтом, а ждёт до `CadExecutionHardLimitPulses` (60 пульсов —
      страховка от зависшего хоста). Вердикт через `TryApplyChainAssessment` сбрасывает режим.
    - **Двойной реплей первого звена (исправлено):** стартовый автоматизм цепочки исполнял свой
      мотор и одновременно открывал цепочку — первое звено реплеилось дважды. Теперь
      `ExecuteAutomatizmWithChains` для стартового автоматизма только ставит
      `_pendingChainActivation` (мотор не исполняется).
    - **R10 (velum, slice-режим):** `CadChainSegmentationRules.SliceByRange(source, seqFrom, seqTo)`
      — слайс по диапазону `seq` с сохранением заголовка; `CadReplayEngine.ReplaySlice` —
      слайс-реплей в **общем** документе цепочки (`EnsureChainDocument`/`_chainDocument`),
      документ между звеньями **не закрывается**; закрытие — `CadReplayChainRunner.CloseChainDocument`
      (при переходе к другой сессии и в `RecipeDispatcher.ResetMotorDispatchState`).
      Метод `Replay` декомпозирован на `RunPlanSteps`/`CompareFingerprint`/`NewOutcome`.
    - **R14 (velum):** `CadReplayDocumentMarker` — заголовок `velum_replay_<sessionId>`;
      движок ставит его `SetTitle2` сразу после `NewDocument` (`MarkReplayDocument`), хост записи
      (`VelumCadSessionCaptureHost.Start`) не подписывается на документ-реплей — иначе контур
      обучения замыкается на самого себя.
    - **R7 (velum):** `CadFingerprintRules` переведён на **абсолютный** допуск (решение архитектора
      ревизии 6.5): габариты — абсолютные 1 мм (`DefaultBboxAbsToleranceMeters = 1e-3` м),
      масса/объём — гибрид «абсолютный пол + относительный потолок» (`WithinHybridTolerance`,
      пол 1e-5 кг / 1e-8 м³): относительный допуск на растущей по цепочке массе маскирует
      накопление малых ошибок. Формат лога §5.1 (`max_rel_err.bbox`) не менялся.
    - **Точка входа (velum):** `ReactiveCore\Cad\CadReplayChainRunner.cs` — распознаёт моторное
      действие-носитель звена, резолвит лог сессии и шаблон по `session_id` (заголовок лога;
      `VelumPathExists` — проверка в UI-потоке), исполняет слайс в UI-потоке SolidWorks
      (`VelumSolidEnvironmentBridge.RunOnTaskPaneUiThread`), возвращает вердикт звену через
      `AutomatismResultTracker.NotifyMotorCompletedWithAssessment(startAutomatizmId, ToAssessment(verdict))`
      и закрывает мотор (`NotifyMotorCompleted`). Вызывается из `RecipeDispatcher` **до** поиска
      рецепта (у звена рецепта нет). Защита от повторного диспатча — набор ключей
      `actionId|activationPulse|seqFrom`.
    - Тесты: isida `CadRecipeImageTests` (+3 — контракт `Params` звена, гейты диапазона,
      отбраковка неполных `Params`); velum `CadReplayOutcomeTests` (+2 — абсолютный допуск
      габаритов, гибридное правило массы), `CadChainSegmentationRulesTests` (+2 — `SliceByRange`),
      `CadReplayDocumentMarkerTests` (новый файл, 4 теста).
    - **Гейт приёмки F («повторная сессия запускает цепочку, звенья получают вердикты, дрейф
      ловится на звене») — НЕ проверен живым прогоном.** Требует SolidWorks; проверять после
      сборки адаптера, при включённом флажке «Авторитарная запись».
- `dof_ok=false` — следствие `AddToDB=true` (нет авто-привязки первой точки к origin); по
  предыдущему решению вне MVP, но перед приёмкой этапа 0 требует отдельного решения (полное
  определение эскиза — условие гейта).
- Двойное срабатывание fingerprint-гейта (`stamp=146` и `stamp=150` дважды с разницей ~0.5–0.9 с)
  — реплей будит экспортный ритуал Velum дважды на событие; не блокер, нужен флаг подавления.
- Справка `docs\help\forms\agent-taskpane.html` — упоминание кнопки CadReplay уже убрано вместе с
  UI (`c32efca`); при возврате кнопки страницу справки восстановить.

## 6. Правила и грабли

- Отвечать и думать только на русском. Git-мутации (commit/push/reset/rebase) — только по явной
  просьбе. Минимальные изменения. Следовать `AGENTS.md` обоих репозиториев. В логике isida
  запрещены обращения через `*.Instance`.
- `AccessViolationException` в .NET 4+ — CSE: нужны `[HandleProcessCorruptedStateExceptions]` +
  `[SecurityCritical]` + `catch (AccessViolationException)` / `catch (SEHException)`. После AV
  сессия SolidWorks считается «отравленной» — перезапуск SW; на отладочный период отдельный
  экземпляр SW (случай 101, продолжение / E162).
- COM SolidWorks — только в UI-потоке (`VelumSolidEnvironmentBridge.RunOnTaskPaneUiThread`);
  `dynamic` по COM даёт `RuntimeBinderException` — использовать `InvokeMember`/явные типы.
- `velum.csproj` не SDK-style: новые файлы регистрировать вручную (`<Compile>`).
- В `run_shell_command` запрещены `$()`, `<()`, `>()` — писать файлы через `write_file`/`replace`;
  PowerShell-зонды — ASCII-only; кириллица в выводе bash ломается — читать файлы через `read_file`.
- Кейсбуки: `DEBUG_CASEBOOK_3.md` (случаи 97–101, E155–E162) и `DEBUG_CASEBOOK_REVISION.md`.
- **Правило про макрос SolidWorks (E166, случай 105):** если поведение API неясно (какой бит за что
  отвечает, в каком порядке вызовы) — **не гадать, а попросить оператора записать макрос SolidWorks
  по заданному агентом сценарию** и разобрать его как эталон (`%TEMP%\swxNNNN\Macro*.swb`). Порядок
  разбора: сверить позиции аргументов с PIA-рефлексией → отделить переносимую семантику параметров и
  порядка вызовов от приёмов UI-конвейера (`CreateCornerRectangle`, `SelectByRay` на грани, отсутствие
  `AddToDB`/`EditRebuild3` в макросе — законно). Пример эталона: `Macro1.swb` от 2026-12-15
  (бобышка + вырез; вырез — `FeatureCut4`, направление — `Dir`, `UseFeatScope=True`, размеры по
  имени `Part.Parameter("D1@Эскиз1").SystemValue`).
- Итоги прогонов пишет `CadReplayResultsLog` в `%ProgramData%\VELUM\CadSessions\replay_results.jsonl`
  (append-only, `type:"replay_result"`).