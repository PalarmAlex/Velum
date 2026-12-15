# CadReplay: быстрое введение в курс дела

> Файл создан 2026-12-15 как точка передачи контекста. Актуальное состояние кода Слоя 4
> (реплей Cad-лога в SolidWorks) и открытая проблема. Репозиторий на момент коммита —
> «глючная версия»: код компилируется и тесты зелёные, но живой прогон в SolidWorks
> до конца не доходит.

## 1. Что это и где

- **ТЗ:** `velum_tz_cadops_replay.md` (в корне `isida`, ревизия 6.3). Слой 4 — реплей
  Cad-лога (`velum.cadlog/1.0`) через SolidWorks API.
- **Чистое ядро (без COM):** `ReactiveCore\Cad\`
  - `CadLogModels.cs` — модели лога (`CadSketchPoint`, `CadSketchSegment`, `CadSketchConstraint`,
    `CadSketchDimension`, `CadSketchDsl`, `CadFingerprint`, `CadSessionHeader`, `CadLogRecord`).
  - `CadLogParser.cs` — парсер JSONL (`velum.cadlog/1.0`, `DateParseHandling.None`).
  - `CadSketchContourRules.cs`, `CadTokenCatalog.cs`, `CadReplayOutcome.cs`, `CadReplayPlan.cs`,
    `CadReplayResultsLog.cs` (`replay_results.jsonl` в `%ProgramData%\VELUM\CadSessions\`).
  - `CadReplayGeometryRules.cs` — чистые правила геометрии (плоскости, единицы, направления,
    точка постановки размера, вырожденность отрезка).
- **COM-обвязка:** `ReactiveCore\Cad\CadReplayEngine.cs` (`SldWorks`, `NewDocument`, `SelectByID2`,
  `InsertSketch`, `CreateLine`, `SketchAddConstraints`, `AddDimension`, `FeatureExtrusion2`,
  `FeatureCut3`, `GetMassProperties2`, `GetPartBox`).
- **UI:** кнопка **CadReplay** на панели задач (`Common\VelumAgentTaskPane.cs` +
  `.Designer.cs`), обработчик `Common\Cad\VelumCadReplayQuickRun.cs`.
- **Тесты:** `tests\Cad*Tests.cs` (net8.0, `EnableDefaultCompileItems=false`, чистые классы
  линкуются из `ReactiveCore\Cad\`). Фикстура лога — `tests\CadFixtures\cad_session_static.jsonl`.
- **Сборка:** `./tools/Build-Velum.ps1 Debug` (MSBuild, не `dotnet build`; csproj не SDK-style —
  новые файлы регистрируются вручную в `velum.csproj`).
- **Тесты:** `dotnet test tests\Velum.ReactiveCore.Tests.csproj` — на момент коммита **948/948**.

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

## 3. Открытая проблема (не закрыта)

Живой прогон доходит до `seq 3` (второй эскиз `sk_002`, прямоугольник (10,7.5)–(30,17.5)) и падает:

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

**Что сделать после исправления:** расширить диагностику (печатать и `start`, и `end` через
`FormatMillimeters`, дамп `dsl.Points` при ошибке), добавить регрессионный тест, завести
**случай 102 / эвристика E163** в `DEBUG_CASEBOOK_3.md` (+ строка в указателе) и запись в
`DEBUG_CASEBOOK_REVISION.md`, пересобрать, попросить повторить живой прогон.

## 4. Про закрытие документа в конце

В `CadReplayEngine.Replay` блок `finally` вызывает `CloseDocument(doc)` — документ реплея
закрывается **без сохранения**, итог показывается в MessageBox уже после закрытия. Это
соответствует ТЗ §4. Если нужен остающийся результат — это отдельное изменение поведения
(опция «не закрывать документ» / сохранение копии `.SLDPRT` / показ отчёта до закрытия);
в ТЗ не заложено, требует явного решения.

## 5. Незавершённое

- **Гейт Слоя 4** (ТЗ §6.1): ручной прогон статического лога на живом SolidWorks до `verdict=ok`
  и совпадения fingerprint.
- Случай 102 в кейсбуке — не заведён (см. §3).
- Слои 2 (логгер сессий), 3 (токенизация в канал CadOps, provenance), 5 (`CadDreamMode`),
  §3.7 (`ActionsImage` в isida + `SaveNewEpisode` + `imageId` в `session_header`) — не начаты.
- Открытые вопросы ТЗ §8.1–8.4.
- Справка `docs\help\forms\agent-taskpane.html` — кнопка CadReplay описана; поддерживать при
  изменениях UI.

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
- Итоги прогонов пишет `CadReplayResultsLog` в `%ProgramData%\VELUM\CadSessions\replay_results.jsonl`
  (append-only, `type:"replay_result"`).