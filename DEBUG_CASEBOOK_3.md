# DEBUG_CASEBOOK.md — Протокол отладки Velum (часть 3)

Журнал разобранных ошибок проекта: симптом → проверенные гипотезы (включая **тупиковые**) → корень → исправление → эвристики.

## Как пользоваться

**Перед поиском причины бага — прочитать раздел «Эвристики» и «Указатель случаев».** Если симптом похож на описанный — начинать с уже известного корня, а не с обхода кодовой базы. Повторение заведомо тупиковой ветки считается ошибкой агента.

**После каждого успешно исправленного бага — добавить случай в этот файл** (шаблон ниже). Это обязательная часть работы, наравне с обновлением справки.

Правила ведения:

- Один случай — 25–45 строк. Кратко, но с якорями в коде (`Файл.cs:строка`) и дословными сообщениями лога.
- **Тупиковые ветки обязательны** и пишутся с причиной опровержения. Ценность протокола — в основном в них.
- Случаи не удалять и не перенумеровывать — номера закрепляются в ссылках.
- Эвристику добавлять в раздел «Эвристики» только если она обобщает случай (иначе — остаётся внутри случая).
- Если новый случай дублирует старый — дополнить существующий, а не заводить новый.

## Шаблон случая

```
## Случай N. <Краткий симптом — как его формулирует пользователь>

- **Дата / сборка:**
- **Симптом:** что видно пользователю; при каких условиях воспроизводится и при каких нет.
- **Область:** подсистема, классы, события.
- **Гипотезы и проверки:** нумерованный список; для каждой — что проверено, чем (код/лог/рефлексия), итог «корень» / «опровергнуто: причина».
- **Корень:** причинно-следственная цепочка, одно звено на строку.
- **Доказательство:** лог/строка кода, которая однозначно подтверждает корень.
- **Исправление:** файлы, суть правки, что откачено из неудачных итераций.
- **Проверка:** как убедиться, что починено и что не сломано смежное.
- **Эвристики:** → N, N (номера добавленных правил).
```

## Указатель случаев

| № | Симптом | Область | Статус |
|---|---|---|---|
| 77 | Целочисленный размер (кол-во позиций кругового массива) читается как `4000` вместо `4`; угловой `30°` — как `30.0000000000001` | Чтение/запись параметров шаблона, `VelumTemplateParameterSyncHelper`, `VelumTemplateDocumentFactory`, `VelumTemplateUnitsRules` | исправлено |
| 78 | После создания `*.flist` плашка FLIST гаснет, но состояние панели «Плохо» залипает (P10 прижат), release только при смене документа / кнопке «Н» | Метрики среды SolidWorks, release P10: `VelumSolidMetricPressureOrchestrator`, `VelumSolidMetricCumulativePressureTarget`, `VelumSolidWorksHomeostasisMetrics`, `VelumSolidEnvironmentGate` | исправлено |
| 79 | После создания `*.flist` чертёж сборки ложно помечается «PDF устарел» — требует переэкспорта PDF без реальной правки геометрии | Post-save синхронизация зеркал FLIST (`VelumProductRegistryFlistMirrorSync`), штампы `GetUpdateStamp`/`ModelGeometryStamp`, метрика «PDF устарел» | исправлено (нужна живая проверка) |
| 80 | При экспорте DXF у нелистовой детали в дереве появляется фича «Граничная рамка» и остаётся после экспорта | Экспорт DXF (`VelumDxfExportService.TryExport`), расчёт габарита заготовки (`VelumBlankSizePropertyLinksService.TryEnsure`), `VelumDxfBlankSizeEnsureRules` | исправлено (нужна живая проверка) |
| 81 | Метрика `Velum.Solid.BlankSize.LinksOk` залипает при ручном вводе чисел в Толщина/Ширина/Длина; в сборке при создании «Граничной рамки» в поля не подставляются ссылки | Габарит заготовки (`VelumBlankSizePropertyLinksService.IsPropertyLinkValid`, `TryEnsureAssembly`), новый `VelumBlankSizeLinkRules` | исправлено (нужна живая проверка) |
| 82 | После фикса случая 81 метрика `LinksOk` отпускает/активирует только при закрытии-открытии детали, а не при пульсации | Планировщик пересбора метрик (`VelumSolidProbeRefreshPlanner`, `VelumSolidWorksEventsConnector`), категория `BlankSize`, новый `VelumSolidProbeRefreshRules` | исправлено (живая проверка пройдена 2026-12-09) |
| 83 | При горящей метрике «Габарит заготовки: ссылки» форма выбора воздействий подсвечивает «Запуск экспорта DXF» вместо «Вычислить габарит заготовки» | Подсказка оператору: `VelumProblemContextHint` / `VelumOperatorHintRules` (семья `BlankSize`) | исправлено (живая проверка пройдена 2026-12-09) |
| 84 | Ссылки габарита сборки пишутся на основную вкладку; если свойство объявлено на вкладке «Конфигурация» — в отчётах/спецификациях пусто (SW перекрывает документ значением конфигурации) | Запись/чтение ссылок габарита сборки: `VelumBlankSizePropertyLinksService` (`TryEnsureAssembly`, `TryEvaluateAssemblyLinksValidity`), новый `VelumAssemblyBlankSizeLinkTargetRules` | исправлено (живая проверка пройдена 2026-12-09) |
| 85 | После экспорта PDF чертежа плашка метрики гаснет, но состояние «Плохо» залипает (не отпускается до вкл/выкл пульсации или кнопки «Н»); реанимация E132 после выделения габарита в категорию `BlankSize` | Гейт контекста проб: `VelumSolidWorksHomeostasisMetrics.IsProbeAllowedInContext`, новый `VelumSolidProbeContextGateRules`, `VelumSolidProbeCategoryPolicy`, `TrySampleSingleProbe`; категория `BlankSize` на чертеже | исправлено (живая проверка пройдена 2026-12-09) |

---

## Случай 77. Целочисленный размер (кол-во позиций кругового массива) читается в карточку как `4000` вместо `4`

- **Дата / сборка:** 2026-12-06 / Debug.
- **Симптом:** при привязке шаблона с планшайбой, имеющей отверстия по круговому массиву (4 шт.), параметр `D3@Эскиз2` (кол-во отверстий) попадает в реестр как `4000` вместо `4`. Угловой размер `D4@Эскиз1` (30°) читается как `30.0000000000001`.
- **Область:** `Common\DocumentTemplates\VelumTemplateParameterSyncHelper.cs` (`ReadSketchDimensions`, `TryReadDimensionValue`, `TryApplyDimensionValue`), `Common\DocumentTemplates\VelumTemplateDocumentFactory.cs` (`ApplyParameters`, `TryApplyNonDisplayedParameter`), `Common\DocumentTemplates\VelumTemplateUnitsRules.cs`.
- **Гипотезы и проверки:**
  1. *`NormalizeDimensionName`/дедупликация ломает имя* — **опровергнуто**: `D3@Эскиз2` нормализуется без изменений.
  2. *`Dimension.SystemValue` у целочисленного размера содержит число × 1000* — **опровергнуто**: `SystemValue` целочисленного размера — само число (4), а умножение на `MeterToUnitFactor` (1000) для мм даёт 4000. Значит, к безразмерному числу применён коэффициент длины.
  3. *`GetParameterValue(name, lengthUnit)` корректно обрабатывает целочисленные размеры* — **корень**: метод принимает `swLengthUnit_e`, т.е. единицу ДЛИНЫ; для целочисленного размера он его не резолвит (→ −1), а фолбэк `dim.SystemValue × MeterToUnitFactor` умножает число на 1000.
- **Корень:**
  - `TryReadDimensionValue` не учитывал тип `swDimensionParamTypeInteger` (2), фолбэк `dim.SystemValue × MeterToUnitFactor` умножал целое число на 1000 → 4 → 4000.
  - Аналогично при записи: целое число делилось на 1000 → 4 → 0,004 → геометрия ломалась.
  - Угловой размер `SystemValue` (радианы) → `RadiansToDegrees` → `30.0000000000001` из-за артефактов двойной точности.
- **Доказательство (рефлексия PIA проекта, Xarial.XCad.SolidWorks 0.8.1 / net461):** `IDimension.GetType() -> Int32`; `swDimensionParamType_e`: `swDimensionParamTypeInteger=2` (целочисленный, безразмерный). `SystemValue` целочисленного размера хранит само число без единиц.
- **Исправление:**
  1. `VelumTemplateUnitsRules` — новая чистая функция `IsIntegerDimensionType(paramType)`, возвращающая `true` для `SwDimensionParamTypeInteger=2`.
  2. `VelumTemplateUnitsRules` — новая чистая функция `RoundToDisplayPrecision(value)` — арифметическое округление до 2 знаков (`AwayFromZero`) для устранения COM-артефактов двойной точности.
  3. `VelumTemplateParameterSyncHelper`: новый `IsIntegerDimension`; `TryReadDimensionValue` для целочисленных читает `Dimension.SystemValue` как есть (без умножения на `MeterToUnitFactor`), округляет до 2 знаков; угловой размер округляется до 2 знаков.
  4. `VelumTemplateParameterSyncHelper`: `TryApplyDimensionValue` для целочисленных пишет `SystemValue = numberValue` без конвертации единиц.
  5. `VelumTemplateDocumentFactory`: `ApplyParameters` и `TryApplyNonDisplayedParameter` для целочисленных пишут `SystemValue` без конвертации.
- **Проверка:** `tests\VelumTemplateUnitsRulesTests.cs` — 12 новых тестов (`IsIntegerDimensionType`, `RoundToDisplayPrecision`, регрессия «4 ≠ 4000», «30° не артефакт»); `dotnet test` → **750/750** зелёные; `tools\Build-Velum.ps1 Debug` → EXIT=0. Живая проверка на реальном шаблоне (привязка `.prtdot` с `D3@Эскиз2` = 4 и `D4@Эскиз1` = 30°) — ожидается, в логе должны появиться `целочисленный размер «D3@Эскиз2» (GetType=2), SystemValue=4` и `угловой размер «D4@Эскиз1» (GetType=1), SystemValue=0.5235987755982988 рад → 30°`.
- **Эвристики:** → E131.

## Эвристики (случай 77)

- **E131. `swDimensionParamTypeInteger` (2) — безразмерный счётный размер: кол-во позиций кругового/линейного массива, количество отверстий и т. п.** `SystemValue` хранит само число без единиц длины/угла, `GetParameterValue(name, lengthUnit)` его не резолвит (возвращает −1), а фолбэк `SystemValue × MeterToUnitFactor` даёт `число × 1000` (→ 4 → 4000). Чтение/запись — напрямую `SystemValue` без конвертации единиц, природа размера определяется по `Dimension.GetType() == 2`. Угловые размеры (`GetType() == 1`) после `RadiansToDegrees` округлять до 2 знаков (`Math.Round(value, 2, AwayFromZero)`), иначе COM даёт `30.0000000000001` вместо `30`. Случай 77 **[A]** (PIA-рефлексия + чистые функции покрыты тестами; COM-маршрут — ручная проверка на живом SolidWorks).

---

## Случай 78. После создания `*.flist` плашка FLIST гаснет, но панель залипает в «Плохо» (P10 не отпускается)

- **Дата / сборка:** 2026-12-07 / Debug (коммиты `e635d22` → `3cbbf5d` → `1d72a78` → `f8b2fb0` → `8106d98`).
- **Симптом:** на сетевом томе `Z:\` открыта сборка, горит метрика FLIST (файла нет / устарел). Запускается рецепт `build_print_list`, `*.flist` создаётся, плашка FLIST гаснет, **но состояние панели остаётся «Плохо»** — P10 («Экспортная документация») прижат (`cumulativeEngage param=10 hold target=59 cur=59 (skip rewrite)` каждый пульс). Release происходит только при смене активного документа или по кнопке «Н». Локально (быстрый диск) не воспроизводится уверенно, на `Z:\` — стабильно.
- **Область:** метрики среды SolidWorks и отпускание виталов: `SolidHomeostasis\VelumSolidMetricPressureOrchestrator.cs` (`TryBuildHostWritesBeforeGomeostasis`, `TryComposeFullReleaseWrite`), `SolidHomeostasis\VelumSolidMetricCumulativePressureTarget.cs` (`TryEvaluateParamFromSnapshot`), `SolidHomeostasis\VelumMetricReleaseRules.cs` (`ShouldReleaseParam`), `SolidHomeostasis\MetricProbes\VelumSolidWorksHomeostasisMetrics.cs` (`IsProbeAllowedInContext`, `TrySampleSingleProbe`), `SolidHomeostasis\VelumSolidEnvironmentGate.cs`, `ReactiveCore\RecipeExecutor\RecipeExecutorHandlersPrintList.cs`.
- **Гипотезы и проверки:**
  1. *Кэш `VelumPathExists` держит «нет файла» (TTL 5–20 с), рецепт пишет `*.flist` мимо кэша* — **корень плашки, не релиза**: добавлен `VelumPathExists.Invalidate` + вызов после `File.WriteAllText` (`e635d22`). Плашка погасла, «Плохо» осталось → гипотеза не объясняет залипание P10.
  2. *Лишнее модальное окно «файл не обнаружен»* — **опровергнуто как причина залипания**: промежуточный MessageBox убран, счётчик пропущенных PDF в финальное сообщение (`3cbbf5d`). Только UX.
  3. *Release осиротевшего bad-витала блокируется гейтом `WasEngaged` в `EngageRegistry`* — **опровергнуто**: убрали гейт, добавили `IsInBadZone` (`1d72a78`). Не помогло: `cumulativeRelease param=10` в логе не появляется вообще, до release-ветки не доходит.
  4. *Дорогая проба `Velum.Assembly.Flist.IsOutdated` (скан состава через COM) не успевает в `SolidProbeTimeoutMs=2500` → снимок помечается `partial-timeout` → публикация отменена целиком (`gate=unchanged`), дешёвая `FileExists` выбрасывается вместе с ней* — **корень первого этапа**: рецепт авторитетно знает состояние `*.flist`, публикует обе FLIST-пробы как `good` в gate напрямую (`VelumSolidEnvironmentGate.MergePublishedProbeValues` + `PublishPrintListProbesGoodInGate`, `f8b2fb0`). Плашка гасла надёжнее, **но P10 продолжал залипать** → неполный корень.
  5. *`TryEvaluateParamFromSnapshot` для P10 даёт `pressureDelta==0`, но `ShouldReleaseParam==false` из-за `snapshotCompleteForParam==false`* — **корень**: в `GetPublishedSnapshot keys=...` **нет** `Velum.Solid.Pdf.DrawingPathAvailable`, но она проходит гейт контекста и засчитывается в `influencingCount`. Лог: `IsActiveMetricPressing MISS probe=Velum.Solid.Pdf.DrawingPathAvailable` стабильно каждый цикл.
- **Корень:**
  - `IsProbeAllowedInContext` для `PdfDrawingPathAvailable` на сборке возвращает `true` (ветка `IsAssemblyDocument`), т.е. проба считается влияющей на P10.
  - `TrySampleSingleProbe` для сборки **без edit-target** по этой пробе возвращает `false` (нет модели-источника) → проба **не попадает** в опубликованный снимок gate.
  - `TryEvaluateParamFromSnapshot`: `influencingCount++`, но `presentCount` не растёт → `snapshotCompleteForParam = presentCount==influencingCount` = `false`.
  - `ShouldReleaseParam(hasBad=false, complete=false, allGood=…)` = `false` → `TryComposeFullReleaseWrite` не вызывается → P10 держится до аварийного release при смене документа / кнопке «Н».
  - Дорогой FLIST-скан на `Z:\` лишь маскировал картину: пока `IsOutdated` таймаутил, снимок вообще не публиковался; после `f8b2fb0` снимок полон по FLIST, но дыра по `PdfDrawingPathAvailable` осталась и держала `snapshotCompleteForParam=false`.
- **Доказательство (лог `docs/123.txt`):** до фикса — `IsActiveMetricPressing MISS probe=Velum.Solid.Pdf.DrawingPathAvailable` при живом `cumulativeEngage param=10 … (skip rewrite)` и полном отсутствии `cumulativeRelease param=10`. После `8106d98` — `created …022.Е01.flist items=5` → `MetricPressure cumulativeRelease param=10 pulse=8 target=100,000 cur=59,000` → `OverallState pulse=8 Bad→Well`.
- **Исправление:**
  1. `VelumSolidWorksHomeostasisMetrics.IsProbeAllowedInContext`: в ветке `ExportDocumentation` для `IsDrawingPathProbeKey` — если `editContext.IsAssemblyDocument && !editContext.HasPartLevelProbeTarget`, вернуть `false` (проба не опрашивается → не влияющая). На сборке с edit-target (`HasPartLevelProbeTarget==true`, есть `EditTargetPartModel`) — как раньше, легитимно опрашивается.
  2. Предшествующие (оставлены, часть цепочки): `VelumPathExists.Invalidate` (`e635d22`), `MergePublishedProbeValues` + `PublishPrintListProbesGoodInGate` (`f8b2fb0`), релиз осиротевшего bad-витала (`1d72a78`). Откачено неудачных нет — каждая ветка чинила свой слой.
- **Проверка:** `tools\Build-Velum.ps1 Debug` → EXIT=0; `dotnet test tests\Velum.ReactiveCore.Tests.csproj` → **755/755** зелёные. Живая проверка на `Z:\` (создание `*.flist` на сборке без edit-target): плашка гаснет **и** панель выходит из «Плохо» за 1 пульс (`Bad→Well`) без смены документа и кнопки «Н» — пройдено. Смежное: release P10 по-прежнему требует полного снимка (случай 75/E129 не сломан — ложного Well при неизвестности нет).
- **Эвристики:** → E132, E133.

## Эвристики (случай 78)

- **E132. Гейт применимости пробы к контексту и её фактическая опрашиваемость обязаны совпадать.** Если `IsProbeAllowedForDocumentContext`/`IsProbeAllowedInContext` считает пробу влияющей на P_i, но `TrySampleSingleProbe` возвращает `false` (проба не попадает в `GetPublishedSnapshot`), то в `TryEvaluateParamFromSnapshot` растёт `influencingCount`, но не `presentCount` → `snapshotCompleteForParam=false` → `ShouldReleaseParam=false` → **release P_i блокируется навсегда, «Плохо» залипает**. Правила: проба, которую нельзя опросить в текущем контексте (напр. `PdfDrawingPathAvailable` на сборке без edit-target — нет `EditTargetPartModel`), не должна проходить гейт контекста. Проверять парность: множество `SelectProbeKeysForCategories`/`TrySampleSingleProbe` ⊆ множества `IsProbeAllowedInContext`. Случай 78 **[A]** (лог + фикс гейта; регрессия — живая проверка Bad→Well).
- **E133. Диагностика залипания «Плохо»: отсутствие `cumulativeRelease param=N` при погасшей плашке = снимок неполон, а не «нет давления».** Признаки в трассировке пульса (`PulseSolidHomeostasis=true`, `SolidHomeostasisDebugLog=true`): (а) `IsActiveMetricPressing MISS probe=<key>` повторяется стабильно — проба влияющая, но её нет в `GetPublishedSnapshot keys=…`; (б) есть `cumulativeEngage … (skip rewrite)`, но нет ни `cumulativeRelease`, ни `deltaSum` — значит `pressureDelta==0` (все видимые пробы good), но `ShouldReleaseParam` отсекает по `snapshotCompleteForParam`. Искать пробел между «списком влияющих на P_i проб» и `keys=` снимка. Случай 78 **[A]**.

## Случай 79. После создания `*.flist` чертёж сборки ложно помечается «PDF устарел» **[D — корень по коду, живая проверка ожидается; см. `DEBUG_CASEBOOK_REVISION.md` 4.5]**

- **Дата / сборка:** 2026-12-08 / Debug (после FLIST-фичи `8295181`, `c4ef8b2`, `d689417`, `cb8f7bd`; HEAD `4edea08`).
- **Симптом:** на сборке создаётся файл пакетной печати `*.flist` (рецепт `build_print_list`). Сразу после этого метрика экспортной документации показывает «PDF устарел» для чертежа этой сборки — предлагает переэкспортировать PDF, хотя геометрия сборки не менялась.
- **Область:** post-save синхронизация зеркал FLIST `Common\ProductRegistry\Integrity\VelumProductRegistryFlistMirrorSync.cs` (`TrySyncAssembly`, `ResolveLightweight`), вызываемая из `SolidHomeostasis\VelumSolidWorksEventsConnector.cs:824` (`OnAssyFileSavePostNotify`); штампы `Common\ProductRegistry\VelumProductRegistryExportMetaSync.cs:478` (`TryReadSnapshot`, `:535 snap.ModelGeometryStamp = modelStamp`); правило `ReactiveCore\VelumPdfOutdatedRules.cs:124` (`IsPdfOutdatedByModelGeometry`).
- **Гипотезы и проверки:**
  1. *`NotifyRegistryChanged()` в `UpsertFlistMirrors` вызывает каскадную перезагрузку реестра и пересчёт PDF* — **опровергнуто**: `store.UpdateItem(…, persist:true)` → `store.Save()` сам вызывает `NotifyRegistryChanged()` только при фактической записи (DEBUG_CASEBOOK_1:204). Правка с удалением вызова была нанесена и **откачена**.
  2. *Запись зеркал FLIST (`FlistFileExists`/`FlistOutdated`) сама по себе задевает метрику «PDF устарел»* — **опровергнуто**: эти поля читает только FLIST-флеет-сканер; вердикт PDF берётся из `ModelGeometryStamp`/`PdfModelStampAtExport`.
  3. *Post-save хук зеркал FLIST вызывает `ResolveLightweight` (`assemblyDoc.ResolveAllLightWeightComponents(false)` + `modelDoc.EditRebuild3()`) → растёт `GetUpdateStamp()` сборки → на следующем сохранении он пишется в `ModelGeometryStamp` → `IsPdfOutdatedByModelGeometry` возвращает `true`* — **корень** (по коду; живой проверки нет, см. «Проверка»). Для сборки fallback-ветка без `PdfModelStampAtExport` отключена (`partIsSldprt`-guard), срабатывает прямое сравнение A `ModelGeometryStamp > PdfModelStampAtExport`.
- **Корень:**
  - `TrySyncAssembly` (из `TrySyncAfterSave`) решал lightweight-компоненты и перестраивал сборку ради корректного скана состава.
  - `EditRebuild3()` в post-save хуке поднимает `GetUpdateStamp()` сборки без реальной правки геометрии (тот же класс эффекта, что E38/E63/E99).
  - `VelumProductRegistryExportMetaSync.TryReadSnapshot` пишет выросший штамп в `item.ModelGeometryStamp` сборки.
  - `VelumPdfOutdatedRules.IsPdfOutdatedByModelGeometry` видит `ModelGeometryStamp > PdfModelStampAtExport` → ложный вердикт «PDF устарел».
- **Доказательство:** кодовое — `VelumProductRegistryFlistMirrorSync.cs:ResolveLightweight` (было) вызывал `EditRebuild3`; `VelumProductRegistryExportMetaSync.cs:535` пишет `snap.ModelGeometryStamp = modelStamp`; `VelumPdfOutdatedRules.cs:124` сравнивает штампы. Прямого лога «PDF устарел» после `.flist` в текущей сессии нет — корень выведен из цепочки вызовов, требует подтверждения живой проверкой.
- **Исправление:**
  - `VelumProductRegistryFlistMirrorSync.TrySyncAssembly`: удалён `ResolveLightweight`; хук стал read-only. Порядок: `BuildFlistPath` → дешёвая `VelumPathExists.FileExists(flistPath)` → при отсутствии файла пишется зеркало отсутствия → при `VelumPrintListAssemblyScanner.CountUnresolvedLightweight(assemblyDoc) > 0` пишется `UpsertFlistMirrors(assemblyPath, true, null)` без перестройки и без проверки состава (согласовано с пробой `VelumAssemblyFlistProbe`, которая при lightweight тоже не проверяет состав) → иначе `TryScan` + `VelumPrintListFlistRules.Compare` → `UpsertFlistMirrors(assemblyPath, true, !diff.IsEmpty)`.
  - Удалён неиспользуемый приватный `ResolveLightweight`. `using SolidWorks.Interop.swconst` оставлен (нужен `swDocumentTypes_e` в `TrySyncAfterSave`).
- **Проверка:** `tools\Build-Velum.ps1 Debug` → EXIT=0; `dotnet test tests\Velum.ReactiveCore.Tests.csproj --no-restore` → **756/756** зелёные. Регресс-тест не добавлен: корень COM-зависим (`EditRebuild3`/`GetUpdateStamp`/`AssemblyDoc`), чистой логики для выноса в `*Rules` нет; подтверждение — живая проверка (создать `.flist` на сборке, убедиться, что метрика PDF не загорается).
- **Эвристики:** → E134.

## Эвристики (случай 79)

- **E134. Служебный post-save хук (зеркала реестра, индексация, скан состава) обязан быть read-only по отношению к модели.** Любой `EditRebuild3()`/`ResolveAllLightWeightComponents()`/rebuild внутри обработчика `*FileSavePostNotify` поднимает `GetUpdateStamp()` документа без реальной правки геометрии; на следующем сохранении выросший штамп пишется в `ModelGeometryStamp` и правило `IsPdfOutdatedByModelGeometry` ложно возвращает «PDF/чертёж устарел». Правило: если хуку нужен раскрытый состав сборки, а компоненты lightweight — **не перестраивать**, а записать зеркало «состав не проверен» (`outdated = null`), как это делает проба `VelumAssemblyFlistProbe`; скан состава делать только при отсутствии lightweight. Признак-симптом: метрика «устарел» загорается сразу после служебной операции (создание `.flist`, индексация), хотя пользователь геометрию не менял. Связано с E38/E63/E99 (рост `GetUpdateStamp` ≠ правка геометрии). Случай 79 **[A]**.

## Случай 80. При экспорте в DXF у детали создаётся «Граничная рамка» и остаётся в дереве модели

- **Дата / сборка:** 2026-12-08 / Debug (HEAD `b601909`; регрессию внесли `1078881` «расчет габаритов не листовых деталей» и `b601909` «габарит заготовки считается и для сборки (граничная рамка)»).
- **Симптом:** пользователь экспортирует DXF обычной (нелистовой) детали; в дереве построения появляется штатная фича SolidWorks «Граничная рамка» (Bounding Box) и остаётся в модели после экспорта. У листовых деталей симптома нет. Пользователь подозревает, что свежий коммит расчёта габарита «прицепил» создание рамки к DXF.
- **Область:** `ReactiveCore\Export\VelumDxfExportService.cs` (`TryExport`), `ReactiveCore\VelumBlankSizePropertyLinksService.cs` (`TryEnsure`, `TryEnsureBoundingBoxFeature`), `ReactiveCore\Export\VelumDxfPartGeometryHelper.cs` (`ShouldSkipSketchForExport`), `ReactiveCore\Export\VelumDxfBlankSizeEnsureRules.cs` (новый).
- **Гипотезы и проверки:**
  1. *Рамку создаёт сам геометрический экспортёр (эскиз рамки попадает в DXF и создаётся им же)* — **опровергнуто**: `VelumDxfPartGeometryHelper.ShouldSkipSketchForExport` (`:131`) только **пропускает** эскизы с именами «Граничная рамка»/«Bounding Box» (`:146`), фич не создаёт.
  2. *Рамку создаёт post-save координатор габарита (случай 1, CB1)* — **опровергнуто**: `VelumBlankSizeLinksOnSaveCoordinator` удалён 2026-12-07, из `FileSavePostNotify` `TryEnsure` больше не вызывается.
  3. *Рамку создаёт проба/метрика габарита при пульсации* — **опровергнуто**: `TryEnsure` вызывается только из рефлекс-мотор-рецепта `ensure_blank_size_property_links` и из DXF-экспорта (примечание к случаю 1, CB1).
  4. *`TryExport` вызывает `TryEnsure` безусловно, а `TryEnsure` с коммита `1078881` для нелистовой детали создаёт штатную фичу «Граничная рамка»* — **корень**.
- **Корень:**
  - `TryEnsure` (коммит `1078881`) для нелистовой детали идёт в ветку `TryEnsureSolidBodyPart` → `TryEnsureBoundingBoxFeature`: `FeatureManager.CreateDefinition(swFmBoundingBox)` + `CreateFeature` (`VelumBlankSizePropertyLinksService.cs:1353`, `:1375`, `:1388` — якоря смещены правкой случая 81) — то есть **создаёт фичу в модели**.
  - В `VelumDxfExportService.TryExport` стоял **безусловный** вызов `VelumBlankSizePropertyLinksService.TryEnsure(modelDoc, "repair", out _)` «до resolve имени» — он был нужен только для живых ссылок L/W/T листовой детали (cut-list/FlatPattern).
  - Следствие: любой экспорт DXF нелистовой детали создавал «Граничную рамку», которая оставалась после экспорта. У листовых ветка BoundingBox не выполняется (`TryEnsureSheetMetalCutList`), поэтому там симптома не было.
- **Доказательство:** `VelumDxfExportService.cs:222` — условный вызов после фикса (до фикса безусловный на `:220`; строка сместилась); `VelumBlankSizePropertyLinksService.cs:118` — ветка «Нелистовая деталь: штатная фича "Граничная рамка"»; `:1353` — `TryEnsureBoundingBoxFeature`; `:1375`/`:1388` — `CreateDefinition`/`CreateFeature` (якоря смещены правкой случая 81). Экспортёр больше нигде фич не создаёт (`VelumDxfPartGeometryHelper` только читает и пропускает).
- **Исправление:**
  1. Новый чистый класс `ReactiveCore\Export\VelumDxfBlankSizeEnsureRules.cs`: `ShouldEnsureLinks(bool isSheetMetalPart, bool hasFlatPattern)` → `isSheetMetalPart && hasFlatPattern` (без COM, с XML-комментариями и ссылкой на случай 80).
  2. `VelumDxfExportService.TryExport`: безусловный вызов заменён на условный — `TryEnsure` вызывается только когда деталь листовая **и** имеет развёртку (`IsSheetMetalPart` + `TryFindFlatPatternFeature != null`), с комментарием о причине.
  3. `velum.csproj` — `<Compile Include="ReactiveCore\Export\VelumDxfBlankSizeEnsureRules.cs" />` (после `VelumDxfPartGeometryHelper.cs`).
  4. `tests\VelumDxfBlankSizeEnsureRulesTests.cs` — 4 факта (листовая+развёртка → true; листовая без развёртки → false; нелистовая без развёртки → false; нелистовая с признаком развёртки → false) + линк класса в `tests\Velum.ReactiveCore.Tests.csproj`.
  5. `docs\help\forms\dxf-suffixes.html` — в `.note` про габарит заготовки: рамку создаёт именно команда расчёта габарита, сам экспорт DXF в дерево детали ничего не добавляет; у нелистовой детали с пустыми полями экспортёр сообщит о незаполненных свойствах суффикса и попросит сначала выполнить расчёт габарита.
- **Проверка:** `tools\Build-Velum.ps1 Debug` → EXIT=0; `dotnet test tests\Velum.ReactiveCore.Tests.csproj --no-restore` → **760/760** зелёные. Смежное: листовая деталь с развёрткой по-прежнему получает живые ссылки L/W/T перед resolve имени (экспорт суффиксов не сломан); нелистовая с пустыми полями получает понятное сообщение вместо молчаливого создания рамки. Живая проверка (экспорт DXF нелистовой детали → в дереве нет «Граничной рамки») — ожидается.
- **Эвристики:** → E135.

## Эвристики (случай 80)

- **E135. Команда экспорта обязана быть read-only по отношению к модели.** Любая «подготовка/ремонт ссылок» внутри экспортёра (`TryExport` и его хелперы) допустима только если она не создаёт и не перестраивает фичи документа; вызов сервиса, который умеет создавать фичи (`TryEnsure` → `CreateDefinition(swFmBoundingBox)` + `CreateFeature`), нужно гейтить условием, при котором эта ветка заведомо не сработает (для DXF — `isSheetMetalPart && hasFlatPattern`, ссылки на cut-list). Признак-симптом: после экспорта в модели появляется служебная фича («Граничная рамка», эскиз, уравнение), которой пользователь не создавал; у листовых деталей симптома нет, потому что их ветка работает с cut-list/FlatPattern. Проверять побочные эффекты по всей цепочке вызываемого сервиса, а не по его названию («repair» звучит как чтение). Связано с E134 (служебные хуки не меняют модель) — общий принцип «служебный код не оставляет следов в дереве». Случай 80 **[A]** (чистое правило покрыто тестами; живая проверка SolidWorks ожидается).

## Случай 81. Метрика габарита заготовки залипает при ручном вводе чисел; в сборке не подставляются ссылки на рамку

- **Дата / сборка:** 2026-12-08 / Debug (HEAD после случая 80; регрессию внесли `1078881` «расчёт габаритов нелистовых деталей» и `b601909` «габарит заготовки и для сборки»).
- **Симптом:**
  1. Нелистовая деталь: в поля Толщина/Ширина/Длина вручную вводят числа — метрика `Velum.Solid.BlankSize.LinksOk` **не отпускает** (давление сохраняется). Отпускает только после создания штатной «Граничной рамки». После удаления рамки и очистки полей метрика не активируется — «двойное залипание». Ожидаемое поведение (как раньше): нет валидного числа хотя бы в одном поле → метрика давит; во всех полях валидные числа → отпускает.
  2. Сборка: после создания «Граничной рамки» в поля Высота/Ширина/Длина **не подставляются** ссылки на параметры рамки (у детали подставляются).
- **Область:** `ReactiveCore\VelumBlankSizePropertyLinksService.cs` (`IsPropertyLinkValid`, `ShouldWriteProperty`, `TryBuildLinkValues`, `TryReadCutListPropertyResolved`, `TryEnsureAssembly`), новый `ReactiveCore\VelumBlankSizeLinkRules.cs`.
- **Гипотезы и проверки:**
  1. *Метрика залипает из-за устаревшего кэша/непересчёта при ручном вводе* — **опровергнуто**: метрика читает свойства через `CustomPropertyManager.Get2` каждый пульс; значение меняется сразу, но вердикт `LinksOk` остаётся bad.
     - **⚠ УТОЧНЕНО случаем 82 (CB3):** «читает каждый пульс» — неверно. Проба опрашивается только когда категория `BlankSize` помечена устаревшей; при правке свойств она не помечалась, и проба **не опрашивалась** (в снимке сохранялось старое значение). Валидность значения (`E136`) действительно была вторым, независимым корнем — оба подтвердились.
  2. *Проверка ссылок неверно оценивает ручной ввод как невалидный* — **корень бага №1**: `IsValidLink(raw, resolved)` требовала, чтобы сырое значение «походило на ссылку» (`LooksLikeLink`: `@` или `"SW-`). Ручное число (`10`) не похоже на ссылку → `false` → метрика давит. Пользователь подтвердил: ручная ссылка вида `D2@Эскиз1@@1@Деталь1.SLDPRT` метрику отпускает — т.е. дело именно в форме значения, а не в отсутствии рамки.
  3. *Нужна собственная проверка корректности ссылки через API SolidWorks (получить значение по ссылке) на каждом пульсе* — **тупиковая ветка**: медленно (COM на каждом такте) и избыточно. «Вычисленное значение» (`resolved`, второй `out` `Get2`) SolidWorks уже отдаёт посчитанным для любой ссылки и ручного ввода: число = валидно, пусто/текст = битая ссылка. Собственный парсер ссылок не нужен.
  4. *В сборке ссылки не подставляются из-за другой ветки кода/невалидного имени фичи* — **корень бага №2**: в `TryEnsureAssembly` ссылки строились как `BuildBoundingBoxLink(prop, boxName, string.Empty, fileName)` — без сегмента конфигурации. Формат ссылки SolidWorks требует `<свойство>@@@<фича>@@<конфигурация>@<файл>`; в детали конфигурация всегда попадала в `writeConfigs`, поэтому там работало, а в сборке с `string.Empty` ссылка получалась нерабочей.
- **Корень:**
  - `IsValidLink` требовал «похожести на ссылку» от сырого значения, отбрасывая легальный ручной ввод числа → метрика `LinksOk` залипала.
  - `TryEnsureAssembly` передавал пустую конфигурацию в `BuildBoundingBoxLink`, ломая синтаксис ссылки для сборки.
- **Доказательство:** `VelumBlankSizePropertyLinksService.cs` — прежний `IsValidLink(raw, resolved)` вызывал `LooksLikeLink(raw)` до разбора `resolved`; пользователь подтвердил, что живая ручная ссылка (`…@Деталь1.SLDPRT`) отпускает метрику, а число — нет. `BuildBoundingBoxLink(prop, boxName, string.Empty, fileName)` в `TryEnsureAssembly` до фикса; формат ссылки `SW-Total Bounding Box Length@@@Bounding Box@@Default<As Machined>@Strongback.SLDPRT` (веб-справка SolidWorks).
- **Исправление:**
  1. Новый чистый класс `ReactiveCore\VelumBlankSizeLinkRules.cs` (public static, без COM, XML-комментарии): `IsValidLinkValue(raw, resolved)` — главный критерий `resolved` = положительное число; затем допускаются пустой raw, живая ссылка, ручное число; произвольный текст/битая ссылка/0/отрицательные — невалидны. Плюс `IsEffectivelyEmpty`, `LooksLikeLink`, `TryParsePositiveNumber`.
  2. `VelumBlankSizePropertyLinksService.cs`: удалены приватные `IsValidLink`/`LooksLikeLink`/`IsEffectivelyEmpty`/`TryParsePositiveNumber`, вызовы заменены на `VelumBlankSizeLinkRules.*` (в `IsPropertyLinkValid`, `ShouldWriteProperty`, `TryBuildLinkValues`, `TryReadCutListPropertyResolved`); убран `using System.Globalization`.
  3. `TryEnsureAssembly`: добавлен `linkConfig = VelumRecipeSolidWorksCustomProperties.ResolveConfigurationKey(modelDoc, "active")`; все три `BuildBoundingBoxLink` (Высота/Ширина/Длина) получают `linkConfig` вместо `string.Empty`.
  4. `velum.csproj` — `<Compile Include="ReactiveCore\VelumBlankSizeLinkRules.cs" />`; `tests\Velum.ReactiveCore.Tests.csproj` — линк класса + новый файл теста.
  5. `tests\VelumBlankSizeLinkRulesTests.cs` — 8 фактов (ручное число, единицы, живая ссылка, пустые, битая ссылка, текст, 0/отрицательные).
- **Проверка:** `tools\Build-Velum.ps1 Debug` → EXIT=0; `dotnet test tests\Velum.ReactiveCore.Tests.csproj --no-restore` → **767/767** зелёные (было 760, +7). Смежное: живая ссылка и ручной ввод теперь равноправно валидны, битая ссылка (resolved не число) по-прежнему давит. Живая проверка в SolidWorks — ожидается: (а) ручной ввод чисел отпускает `LinksOk`; (б) в сборке после создания рамки в Высота/Ширина/Длина появляются ссылки.
- **Эвристики:** → E136.

## Эвристики (случай 81)

- **E136. Валидность ссылки на свойство SolidWorks определяется по «Вычисленному значению» (`resolved` из `CustomPropertyManager.Get2`), а не по форме сырой строки.** SolidWorks сам вычисляет живую ссылку и ручной ввод: положительное число в `resolved` = валидно, пусто/текст = битая ссылка или пустое поле. Требование «сырое значение должно быть похоже на ссылку» (`@`, `"SW-`) ошибочно отбрасывает легальный ручной ввод числа и залипает в метрике. Собственный парсер/резолвер ссылок через API на каждом пульсе не нужен — это медленно и избыточно. Отдельно: формат ссылки на фичу требует сегмент конфигурации `<свойство>@@@<фича>@@<конфигурация>@<файл>`; передача `string.Empty` вместо конфигурации ломает подстановку (проявляется только там, где нет явного `writeConfigs`, напр. сборка). Случай 81 **[A]** (чистое правило покрыто тестами; живая проверка SolidWorks ожидается).

## Случай 82. Метрика габарита после фикса 81 обновляется только при закрытии/открытии детали, а не при пульсации

- **Дата / сборка:** 2026-12-09 / Debug (живая проверка фикса случая 81, коммит `e965bb8`).
- **Симптом:** после вчерашнего фикса (валидность по `resolved`) ручной ввод чисел в Толщина/Ширина/Длина отпускает `Velum.Solid.BlankSize.LinksOk`, **но только если закрыть и заново открыть деталь**. При активной пульсации метрика не обновляется ни после ввода, ни после Save.
- **Область:** `SolidHomeostasis\MetricProbes\VelumSolidProbeRefreshPlanner.cs` (`TryPlanRefreshOnPulse`, saveFlag-ветки), `SolidHomeostasis\VelumSolidWorksEventsConnector.cs` (`ModifyStaleCategories`, `SaveStaleCategories`), `SolidHomeostasis\MetricProbes\VelumSolidWorksHomeostasisMetrics.cs` (`SelectProbeKeysForCategories`, `MergeProbeResults` в `VelumSolidEnvironmentBridge`), новый `SolidHomeostasis\MetricProbes\VelumSolidProbeRefreshRules.cs`.
- **Гипотезы и проверки:**
  1. *Залип по-прежнему в валидации (`VelumBlankSizeLinkRules`)* — **опровергнуто**: после закрытия/открытия детали тот же состав свойств даёт другой вердикт — значит правило значения корректно, проблема в **непересборе** пробы.
  2. *Проба опрашивается каждый такт, но результат не публикуется (гейт/таймаут)* — **опровергнуто кодом**: `TryPlanRefreshOnPulse` возвращает `categoriesToCollect`, `SelectProbeKeysForCategories` берёт ключи только помеченных категорий, `MergeProbeResults` сохраняет старые значения несобранных ключей. Для `BlankSize` нет ни одного маркера при правке свойств.
  3. *Категория `BlankSize` помечается через события SW* — **опровергнуто кодом**: `ModifyStaleCategories = PartMaterial|ExportDocumentation`, `SaveStaleCategories = Document|PartMaterial|ExportDocumentation` — `BlankSize` отсутствует в обоих наборах.
  4. *Категория помечается по изменению `UpdateStamp` в планировщике* — **опровергнуто для ручного ввода**: правка пользовательских свойств не перестраивает модель, `GetUpdateStamp()` не меняется; ветки clean→dirty и dirty→clean помечают `Document|PartMaterial|ExportDocumentation`, но тоже без `BlankSize`.
  5. *Открывание детали помечает `BlankSize` — потому и «лечит»* — **подтверждено и есть маркер симптома**: `ResetForDocumentChange()` выставляет `_pendingCategories = Full`; `ResolveCategoriesForContext` включает `BlankSize` только при смене docKey/старте пульса.
- **Корень:** ни один маршрут пометки устаревания (события Modify/Save, переходы saveFlag, изменение UpdateStamp) не включает категорию `BlankSize`. Единственные пересборы пробы — смена/открытие документа (`Full`), старт цикла пульса (`Full`) и изменение `UpdateStamp` (ручной ввод чисел его не даёт). Комментарий категории «пересобирается вместе с `Document`» не был реализован в saveFlag-ветках и Save-наборе.
- **Доказательство (якоря до правки):** `VelumSolidWorksEventsConnector.cs:72`/`:80` — наборы без `BlankSize`; `VelumSolidProbeRefreshPlanner.cs` saveFlag-ветки — только `Document|PartMaterial|ExportDocumentation`; `VelumSolidEnvironmentBridge.cs` `MergeProbeResults` — несобранные ключи остаются со старыми значениями; `VelumSolidProbeRefreshPlanner.ResetForDocumentChange` — `_pendingCategories = Full` (почему помогало переоткрытие).
- **Исправление:**
  1. Новый чистый класс `SolidHomeostasis\MetricProbes\VelumSolidProbeRefreshRules.cs`: `ResolveCategoriesForSaveFlagTransition(isDrawingDocument, hasPartLevelProbeTarget)` → `Document | BlankSize` (+`ExportDocumentation` для чертежа, +`PartMaterial|ExportDocumentation` при детали-цели). Без COM, линкуется в тесты.
  2. `VelumSolidProbeRefreshPlanner.TryPlanRefreshOnPulse`: обе saveFlag-ветки (clean→dirty и dirty→clean) объединены и вызывают `ResolveCategoriesForSaveFlagTransition` — `BlankSize` пересобирается при любом переходе флага сохранения.
  3. `VelumSolidWorksEventsConnector`: `BlankSize` добавлен в `ModifyStaleCategories` (правки свойств без Save, повторные правки при уже dirty-документе) и в `SaveStaleCategories` (пересбор после Save).
  4. `VelumBlankSizePropertyLinksService`: после успешной записи свойств (`Applied`) явно `MarkStale(BlankSize)` во всех трёх ветках (`TryEnsure` листовая, `TryEnsureSolidBodyPart`, `TryEnsureAssembly`) — метрика отпускается на ближайшем пульсе после рецепта, не полагаясь на побочный эффект rebuild.
  5. `velum.csproj` — `<Compile Include="SolidHomeostasis\MetricProbes\VelumSolidProbeRefreshRules.cs" />`; `tests\Velum.ReactiveCore.Tests.csproj` — линки `VelumSolidProbeCategory.cs` + `VelumSolidProbeRefreshRules.cs` + новый файл теста.
  6. `tests\VelumSolidProbeRefreshRulesTests.cs` — 3 факта: деталь-цель / чертёж / сборка без edit-target — во всех `BlankSize` входит в пересбор; на чертеже нет `PartMaterial`.
- **Проверка:** `tools\Build-Velum.ps1 Debug` → EXIT=0; `dotnet test tests\Velum.ReactiveCore.Tests.csproj --no-restore` → **770/770** зелёные (было 767, +3). Тест коннектора событий невозможен: `VelumSolidWorksEventsConnector` жёстко связан с `SolidWorks.Interop`/`Xarial`/`ISIDA` и не линкуется в net8.0-проект; его правка — добавление флага в два константных набора, покрыта тестом чистого правила переходов + живой проверкой. Живая проверка пройдена (2026-12-09, пользователь): при активной пульсации ручной ввод чисел в Толщина/Ширина/Длина отпускает `LinksOk` на ближайшем пульсе, очистка полей активирует обратно; переоткрытие детали не требуется.
- **Эвристики:** → E137.

## Эвристики (случай 82)

- **E137. «Метрика не обновляется на пульсе, но обновляется при переоткрытии документа» = категория пробы не помечается устаревшей, а не «плохая» проба.** Переоткрытие ставит `Full` (`ResetForDocumentChange`), поэтому симптом «лечится» сменой документа — это маркер дыры в маршруте пометки, а не в валидации. Проверять все маршруты пометки: наборы категорий событий SW (`ModifyStaleCategories`/`SaveStaleCategories`/`RegenStaleCategories`), переходы `saveFlag` и `UpdateStamp` в `TryPlanRefreshOnPulse`, `ResolveCategoriesForContext`. Правка пользовательских свойств НЕ меняет `UpdateStamp` (нет rebuild) — для проб, читающих CPM (`BlankSize`), обязательны `Modify`-событие и saveFlag-переходы. Дешёвые пробы (чтение CPM) должны входить в `ModifyStaleCategories`/`SaveStaleCategories`; после сервисной записи свойств (`TryEnsure`) помечать категорию явно, не полагаясь на побочный эффект `ForceRebuild3`. Случай 82 **[A]** (чистое правило переходов покрыто тестами; COM-маршрут событий SW подтверждён живой проверкой 2026-12-09).

## Случай 83. При горящей метрике «Габарит заготовки: ссылки» форма выбора воздействий подсвечивает «Запуск экспорта DXF» вместо «Вычислить габарит заготовки»

- **Дата / сборка:** 2026-12-09 / Debug.
- **Симптом:** открыт листовой документ со пустыми свойствами Толщина/Ширина/Длина — горит плашка метрики «Габарит заготовки: ссылки» (`Velum.Solid.BlankSize.LinksOk`), панель в состоянии проблемы (верно). В форме `VelumOperatorInfluencesPickerForm` рекомендуемым подсвечивается «Запуск экспорта DXF» (id 64), а не «Вычислить габарит заготовки» (id 73).
- **Область:** подсказка оператору — `Isida\VelumProblemContextHint.cs` (`TryGetSuggestedOperatorInfluenceActionId` → `ResolvePreferredFamily` → `ResolvePreferredFamilyFromPressingProbes`, `ClassifyOperatorAction`), чистое ядро `Isida\VelumOperatorHintRules.cs` (enum `OperatorHintFamily`, `ClassifyActionName`, `ResolvePreferredFamily`); данные гомеостаза `%ProgramData%\VELUM\Data\Reflexes\GeneticReflexes.dat`, `...\Actions\InfluenceActions.dat`.
- **Гипотезы и проверки:**
  1. *Рефлекс не возвращает id 73 («Вычислить габарит заготовки») как кандидата* — **опровергнуто**: `GeneticReflexes.dat` для стиля Level2=22 («документация», общий для PDF/DXF/FLIST/габарита) содержит рефлексы 4/5/7/15 с `influence_action_ids = 64, 65, 73, 81` — кандидат 73 есть.
  2. *`ClassifyActionName` распознаёт «Вычислить габарит заготовки»* — **корень (часть имени)**: до правки токенов «габарит» не было, имя давало `None`, и сужение по DXF его отсекало.
  3. *`ResolvePreferredFamilyFromPressingProbes` распознаёт BlankSize-пробу* — **корень (часть проб)**: распознавались только registry / FLIST / PDF / DXF; `Velum.Solid.BlankSize.LinksOk` не попадал ни в одну ветку → семья по пробам `None`.
- **Корень:** тот же класс, что случай 74 (FLIST), эвристика E128 — у класса метрик-проб не было своей «семьи» ни в одном из трёх мест:
  - `ResolvePreferredFamilyFromPressingProbes` не имел ветки BlankSize → семья по горящим пробам = `None`;
  - при `None` в `ResolvePreferredFamily()` включается запасной путь по типу документа: деталь/сборка с part-пробой (`HasPartLevelProbeTarget`) → возвращается `DxfExport`;
  - `ClassifyActionName` не имел токена «габарит» → «Вычислить габарит заготовки» = `None`;
  - сужение `{64,65,73,81}` по `DxfExport` оставляло только 64 → ложная подсветка «Запуск экспорта DXF».
- **Доказательство:** `VelumProblemContextHint.cs` (до правки): в `ResolvePreferredFamilyFromPressingProbes` не было переменной `blankSize`/ветки `IsBlankSizeProbeKey`; ниже `if (editContext.HasPartLevelProbeTarget) return OperatorHintFamily.DxfExport;`. `VelumOperatorHintRules.ClassifyActionName` (до правки): токенов «габарит» нет. `InfluenceActions.dat`: id 64 «Запуск экспорта DXF», id 67 «Габарит заготовки: ссылки» (ProbeKey `Velum.Solid.BlankSize.LinksOk`), id 73 «Вычислить габарит заготовки» (в кандидатах рефлекса Level2=22 есть только 73, не 67).
- **Исправление (по образцу случая 74):**
  - `VelumOperatorHintRules`: enum `OperatorHintFamily` — добавлено значение `BlankSize`; `ClassifyActionName` — токен «габарит» → `BlankSize`, проверяется раньше PDF/DXF (страховка от сваливания габарита в экспорт); `ResolvePreferredFamily` — новый параметр `bool blankSize` с наивысшим приоритетом (порядок: габарит → PDF → DXF → FLIST → реестр; габарит — предпосылка DXF-экспорта, при пустых ссылках экспорт дал бы некорректный результат).
  - `VelumProblemContextHint.ResolvePreferredFamilyFromPressingProbes`: ветка `VelumBlankSizeProperties.IsBlankSizeProbeKey(probeKey) → blankSize`; вызов `VelumOperatorHintRules.ResolvePreferredFamily(blankSize, pdf, dxf, printList, registry)`. Добавлен `using Velum.ReactiveCore;`.
  - Новых файлов нет — правки в уже зарегистрированных `Isida\VelumOperatorHintRules.cs` и `Isida\VelumProblemContextHint.cs` (в `velum.csproj` присутствуют); новых линков в тестовый проект не потребовалось (`VelumOperatorHintRules.cs` уже линкуется).
- **Проверка:** `tools\Build-Velum.ps1 Debug` → EXIT=0; `dotnet test tests\Velum.ReactiveCore.Tests.csproj` → **776** зелёные. Регресс в `tests\VelumOperatorHintRulesTests.cs`: классификация «Вычислить габарит заготовки»/«Габарит заготовки: ссылки» → `BlankSize`; «только BlankSize → BlankSize»; «BlankSize побеждает DXF» и «BlankSize побеждает FLIST». Живая проверка подсветки в форме пройдена (2026-12-09, пользователь): при горящей метрике «Габарит заготовки: ссылки» в `VelumOperatorInfluencesPickerForm` подсвечивается «Вычислить габарит заготовки» (id 73), а не «Запуск экспорта DXF» (id 64).
- **Эвристики:** → E138 (уточняет E128).

## Эвристики (случай 83)

- **E138. (уточняет E128) Класс метрик-проб без своей семьи даёт не только `family = None → Min()`, но и ложный тип-документный фолбэк.** Если `ResolvePreferredFamilyFromPressingProbes` не распознал пробу, а `ResolvePreferredFamily()` по типу документа угадывает семью (деталь/сборка с part-пробой → `DxfExport`), то `family != None` и сужение по кандидатам работает, но по НЕВЕРНОЙ семье: из `{экспорт DXF, экспорт PDF, габарит, печать}` остаётся только DXF. Поэтому при добавлении метрики-пробы (E128) править нужно ВСЕ три места синхронно — probe→family (`ResolvePreferredFamilyFromPressingProbes`), name→family (`ClassifyActionName`) и приоритет (`ResolvePreferredFamily`) — иначе фолбэк по типу документа тихо подменит релевантную подсказку на DXF. Симптом-маркер: «горит метрика X на детали/сборке, а подсвечивается Экспорт DXF». Случай 83 **[A]** (чистое ядро покрыто тестом; живая подсветка подтверждена проверкой 2026-12-09).

## Случай 84. Ссылки габарита сборки пишутся на основную вкладку, но если свойство объявлено на вкладке «Конфигурация» — в отчётах/спецификациях пусто

- **Дата / сборка:** 2026-12-09 / Debug (доработка записи после случаев 81–82).
- **Симптом:** команда расчёта габарита сборки (`TryEnsureAssembly`) писала ссылки Высота/Ширина/Длина от «Граничной рамки» только в `CustomPropertyManager[""]` (основная/документ вкладка). Если те же свойства уже объявлены на вкладке **Конфигурация** (даже пустые), SolidWorks при опросе свойств и выводе в отчёты/спецификации ставит значение вкладки «Конфигурация» **выше** документного → пользователь получал пустые значения в спецификациях, хотя на основной вкладке ссылки заполнены.
- **Область:** `ReactiveCore\VelumBlankSizePropertyLinksService.cs` (`TryEnsureAssembly` — запись; `TryEvaluateAssemblyLinksValidity` — чтение/метрика), новый `ReactiveCore\VelumAssemblyBlankSizeLinkTargetRules.cs` (чистое ядро выбора вкладки).
- **Гипотезы и проверки:**
  1. *Достаточно всегда писать в конфигурацию* — **опровергнуто**: если свойства объявлены только на основной вкладке (конфигурации нет или свойства там нет), запись в CPM конфигурации создаст дублирующее свойство, а документное останется — часть потребителей (читают document) его не увидит. Нужен выбор по факту объявления.
  2. *Метрику можно не трогать* — **опровергнуто**: `TryEvaluateAssemblyLinksValidity` читал только `docCpm`; после записи в конфигурацию document остался бы пустым → метрика `LinksOk` залипла бы (случай 82/E137 по другому слою). Чтение обязано резолвить ту же вкладку, что и запись.
- **Корень:** отсутствие учёта иерархии вкладок SW (Конфигурация > Document) при выборе CPM для записи/чтения ссылок габарита сборки.
- **Исправление:**
  1. Новый чистый класс `ReactiveCore\VelumAssemblyBlankSizeLinkTargetRules.cs`: `UseConfigurationTab(configManagerAvailable, propertyExistsInConfiguration) = configManagerAvailable && propertyExistsInConfiguration` (без COM, XML-комментарии).
  2. `VelumBlankSizePropertyLinksService`: приватный `AssemblyLinkTargetsConfiguration(configCpm, name)` — вызывает чистое правило, наличие свойства в конфигурации проверяет `VelumRecipeSolidWorksCustomProperties.TryPropertyExists` (через `GetNames`, без `Get6`). Новая обёртка `TryWriteAssemblyLink` выбирает CPM (конфигурация/документ) на каждое свойство; в `TryEnsureAssembly` вместо трёх прямых `TryWritePropertyIfNeeded(docCpm,…)` — `TryWriteAssemblyLink(docCpm, configCpm, …)`, лог помечает `->config`/`->doc`. `configCpm = TryGetConfigurationPropertyManager(modelDoc, linkConfig)` (пустой `linkConfig` → `null`).
  3. `TryEvaluateAssemblyLinksValidity`: для каждого свойства читает из `configCpm`, если `AssemblyLinkTargetsConfiguration`, иначе `docCpm` (симметрично записи; `activeConfig = ResolveConfigurationKey(modelDoc,"active")`).
  4. `velum.csproj` — `<Compile Include="ReactiveCore\VelumAssemblyBlankSizeLinkTargetRules.cs" />`; `tests\Velum.ReactiveCore.Tests.csproj` — линк класса + новый файл теста.
  5. `tests\VelumAssemblyBlankSizeLinkTargetRulesTests.cs` — 4 факта (объявлено+доступен → config; не объявлено → doc; менеджер недоступен → doc; флаг есть без менеджера → doc).
- **Проверка:** `tools\Build-Velum.ps1 Debug` → EXIT=0; `dotnet test tests\Velum.ReactiveCore.Tests.csproj` → **780** зелёные (было 776, +4). Справка `docs\help\forms\dxf-suffixes.html` — в `.note` про сборку описан выбор вкладки и причина (иерархия SW). Живая проверка пройдена (2026-12-09, пользователь): расчёт габарита сборки пишет ссылки по иерархии — на вкладку Конфигурация, если свойство там объявлено; спецификация/отчёт отдаёт числа.
- **Эвристики:** → E139.

## Эвристики (случай 84)

- **E139. Пользовательские свойства СБОРКИ, которые читает SolidWorks при опросе/спецификациях, надо писать на вкладку «Конфигурация», если свойство там уже объявлено; иначе — на основную вкладку.** Иерархия SW: значение вкладки конфигурации перекрывает документное, поэтому запись только в document при объявленном (пусть пустом) конфигурационном свойстве даёт пустой вывод в отчётах. Признак-симптом: «свойство заполнено на основной вкладке, но в спецификации/отчёте пусто». Писать и **читать** надо из одной и той же резолвящейся вкладки (иначе метрика, читающая document, залипнет при записи в конфигурацию — парность с E137). Наличие свойства проверять `TryPropertyExists` (`GetNames`), не `Get6`. Случай 84 **[A]** (чистое ядро покрыто тестом; COM-маршрут подтверждён живой проверкой 2026-12-09).

## Случай 85. После экспорта PDF чертежа плашка гаснет, а «Плохо» залипает (реанимация E132 через категорию `BlankSize`)

- **Дата / сборка:** 2026-12-09 / Debug (реанимация после `b601909` 08.12 + `95e550b` 09.12; HEAD `5466689`).
- **Симптом:** открыт чертёж, горит метрика экспортной документации. После экспорта чертежа в PDF плашка метрики гаснет, но общее состояние панели остаётся «Плохо» и не отпускается, пока не выключишь/включишь пульсацию или не нажмёшь «Н». Ранее (до 08.12) аналогичное залипание «Плохо» уже лечили (случай 78/E132) — симптом вернулся.
- **Область:** гейт контекста проб `VelumSolidWorksHomeostasisMetrics.IsProbeAllowedInContext`/`IsProbeAllowedForDocumentContext`, `VelumSolidProbeCategoryPolicy.ResolveCategoriesForContext`, `TrySampleSingleProbe` (ветка `IXDrawing`), `VelumSolidProbeRefreshRules.ResolveCategoriesForSaveFlagTransition`, `TryEvaluateParamFromSnapshot`; категория `BlankSize`.
- **Гипотезы и проверки:**
  1. *Release P10 блокирует гейт `SnapshotUntrustworthy` (случай 75)* — **опровергнуто**: плашка гаснет, COM-опрос успешен, доверие не проблема;release отсекается по `snapshotCompleteForParam`, а не по доверию.
  2. *Проба `PdfDrawingPathAvailable` на сборке без edit-target (случай 78)* — **опровергнуто**: фикс `8106d98` на месте, здесь активный документ — чертёж, не сборка.
  3. *На чертеже проба `BlankSize` проходит гейт контекста, но не опрашивается* — **корень**: `IsProbeAllowedInContext` в ветке `IsDrawingDocument` имел отсечки только для `PartMaterial`/`ExportDocumentation`; для новой категории `BlankSize` (выделена из `ExportDocumentation` в `b601909`) срабатывал `return true`. `TrySampleSingleProbe` для `IXDrawing` ветки blank-size не имеет → `return false`.
- **Корень:**
  - `b601909` перенёс пробы габарита из категории `ExportDocumentation` в новую `BlankSize`; на чертеже раньше они отсекались через `IsPdfProbeKey(key)==false`, теперь — через ветку `IsDrawingDocument`, где для `BlankSize` отсечки не было → `IsProbeAllowedInContext==true`;
  - `95e550b` (случай 82) добавил `BlankSize` в `ResolveCategoriesForSaveFlagTransition` для чертежа → экспорт PDF (Save чертежа, clean→dirty→clean) помечает `BlankSize` устаревшей → она попадает в `keysToCollect`;
  - `TryEvaluateParamFromSnapshot`: `IsProbeAllowedForDocumentContext(BlankSize, чертёж)==true` → `influencingCount++`, но пробы нет в снимке (`TrySampleSingleProbe==false`) → `presentCount` не растёт → `snapshotCompleteForParam=false` → `ShouldReleaseParam=false` → release параметра габарита блокируется, «Плохо» держится. Плашка PDF при этом законно гаснет.
- **Доказательство:** `VelumSolidProbeCategoryPolicy.ResolveCategoriesForContext` для чертежа НЕ включает `BlankSize`, а `VelumSolidWorksHomeostasisMetrics.IsProbeAllowedInContext` для чертежа+`BlankSize` возвращал `true` (до правки) — рассинхрон двух гейтов; `TrySampleSingleProbe` ветка `IXDrawing` не содержит `IsBlankSizeProbeKey`.
- **Исправление:**
  1. `VelumSolidWorksHomeostasisMetrics.IsProbeAllowedInContext`: в ветке `IsDrawingDocument` добавить отсечку `BlankSize → false` (синхронно с `CategoryPolicy` и `TrySampleSingleProbe`).
  2. Чистое ядро гейта вынесено в новый `SolidHomeostasis\MetricProbes\VelumSolidProbeContextGateRules.cs` (`IsProbeAllowedOnDocument` по флагам контекста + флагам ключей export-проб), `IsProbeAllowedInContext` теперь только вычисляет флаги и делегирует (поведение идентично, логика тестируется без COM).
  3. `velum.csproj` — `<Compile Include="SolidHomeostasis\MetricProbes\VelumSolidProbeContextGateRules.cs" />`; `tests\Velum.ReactiveCore.Tests.csproj` — линк класса + новый файл теста.
- **Проверка:** `tools\Build-Velum.ps1 Debug` → EXIT=0; `dotnet test tests\Velum.ReactiveCore.Tests.csproj` → **790** зелёные (+10 `VelumSolidProbeContextGateRulesTests`: габарит на чертеже не влияющий; на детали/сборке влияющий; PDF/DXF на чертеже; «Путь pdf» на сборке без edit-target — регресс 78; FLIST/PartMaterial/HostGlobal). Регресс покрыт тестом. Живая проверка пройдена (2026-12-09, пользователь): чертёж, экспорт PDF → плашка гаснет и состояние отпускается за 1 пульс без смены документа и кнопки «Н».
- **Эвристики:** → E140 (дополняет E132).

## Эвристики (случай 85)

- **E140. Выделение пробы в новую категорию требует синхронно править ВСЕ гейты применимости по типу документа.** Категория пробы участвует минимум в трёх местах: `VelumSolidProbeCategoryPolicy.ResolveCategoriesForContext` (какие категории опрашивать на типе документа), `IsProbeAllowedInContext`/`IsProbeAllowedForDocumentContext` (считать ли влияющей) и `TrySampleSingleProbe` (умеет ли опросить). Если новую категорию добавить в планировщик/пометку, но забыть симметричную ветку в гейте контекста (или в сэмплере), проба пройдёт гейт, засчитается влияющей, но не попадёт в снимок → E132-залипание. Признак-маркер: залипание «Плохо» вернулось после рефакторинга категорий без правки `IsProbeAllowedInContext`. Правило: при вводе категории проверять связку `CategoryPolicy ⟺ IsProbeAllowedInContext ⟺ TrySampleSingleProbe` на каждом типе документа (чертёж/деталь/сборка/сборка без edit-target); держать ядро гейта в чистом `*Rules`-классе с тестом на парность. Дополняет E132 (парность гейта и опрашиваемости) конкретным источником рассинхрона. Случай 85 **[A]** (чистое ядро покрыто тестом; COM-маршрут подтверждён живой проверкой 2026-12-09).
