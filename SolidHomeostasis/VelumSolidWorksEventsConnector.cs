using System;
using System.Collections.Generic;
using System.IO;
using ISIDA.Common;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Velum.Configuration;
using Velum.Isida;
using Velum.ReactiveCore;
using Velum.ReactiveCore.Export;
using Velum.UI.AssemblyRegistry;
using Velum.UI.ProductRegistry;
using Xarial.XCad.SolidWorks;

namespace Velum.SolidHomeostasis
{
  /// <summary>
  /// Подписка на события SolidWorks: смена активного документа, регенерация, Save, Modify,
  /// <c>CommandOpenPreNotify</c> для записи команд в <see cref="VelumSolidCommandBuffer"/>.
  /// Отслеживание изменений (MarkStale, геометрия, штампы) работает при готовом ISIDA независимо
  /// от пульсации. Запись в CommandBuffer и адаптер — только при активной пульсации.
  /// События только помечают категории проб устаревшими (<see cref="VelumSolidProbeRefreshPlanner"/>);
  /// COM-опрос — на такте пульса в <see cref="VelumSolidEnvironmentBridge"/>.
  /// </summary>
  internal static class VelumSolidWorksEventsConnector
  {
    private static SldWorks _sw;
    private static ISwApplication _swApp;
    private static DSldWorksEvents_ActiveModelDocChangeNotifyEventHandler _activeModelDocChangeNotify;
    private static DSldWorksEvents_CommandOpenPreNotifyEventHandler _commandOpenPreNotify;

    private static PartDoc _part;
    private static AssemblyDoc _assy;
    private static DrawingDoc _drawing;
    private static DPartDocEvents_RegenPostNotify2EventHandler _partRegen;
    private static DAssemblyDocEvents_RegenPostNotify2EventHandler _assyRegen;
    private static DPartDocEvents_ModifyNotifyEventHandler _partModify;
    private static DAssemblyDocEvents_ModifyNotifyEventHandler _assyModify;
    private static DPartDocEvents_FileSavePostNotifyEventHandler _partSavePost;
    private static DPartDocEvents_FileSaveNotifyEventHandler _partSavePre;
    private static DPartDocEvents_FileSaveAsNotify2EventHandler _partSaveAsPre;
    private static DAssemblyDocEvents_FileSavePostNotifyEventHandler _assySavePost;
    private static DAssemblyDocEvents_FileSaveNotifyEventHandler _assySavePre;
    private static DAssemblyDocEvents_FileSaveAsNotify2EventHandler _assySaveAsPre;
    private static DDrawingDocEvents_FileSavePostNotifyEventHandler _drawingSavePost;
    private static DDrawingDocEvents_FileSaveNotifyEventHandler _drawingSavePre;
    private static DDrawingDocEvents_FileSaveAsNotify2EventHandler _drawingSaveAsPre;
    private static DDrawingDocEvents_ModifyNotifyEventHandler _drawingModify;
    private static DDrawingDocEvents_AddItemNotifyEventHandler _drawingAddItem;
    private static DDrawingDocEvents_DeleteItemNotifyEventHandler _drawingDeleteItem;
    private static DDrawingDocEvents_DimensionChangeNotifyEventHandler _drawingDimensionChange;
    private static DDrawingDocEvents_SketchSolveNotifyEventHandler _drawingSketchSolve;
    private static DDrawingDocEvents_UndoPostNotifyEventHandler _drawingUndoPost;
    private static DDrawingDocEvents_RedoPostNotifyEventHandler _drawingRedoPost;

    /// <summary>
    /// Детали, в которые перед Save сборки дописан DXF pending-штамп (см.
    /// <see cref="VelumExportDocumentationGeometryStampHelper.StampDirtyAssemblyComponents"/>);
    /// после FileSavePostNotify сборки по ним синхронизируются зеркала реестра и список сбрасывается.
    /// </summary>
    private static ModelDoc2[] _assyStampedParts;
    private static DDrawingDocEvents_ViewNewNotify2EventHandler _drawingViewNew;
    private static DDrawingDocEvents_RegenPostNotifyEventHandler _drawingRegenPost;
    private static int _activeModelDocChangeDepth;

    private static readonly VelumSolidProbeCategory RegenStaleCategories =
        VelumSolidProbeCategory.PartMaterial;

    // BlankSize в Modify: правка пользовательских свойств (Толщина/Ширина/Длина) поднимает
    // ModifyNotify, но не меняет UpdateStamp — без этой категории метрика LinksOk
    // не пересобиралась на пульсе (случай 82, CB3). Опрос дешёвый (чтение CPM).
    private static readonly VelumSolidProbeCategory ModifyStaleCategories =
        VelumSolidProbeCategory.PartMaterial |
        VelumSolidProbeCategory.ExportDocumentation |
        VelumSolidProbeCategory.BlankSize;

    private static readonly VelumSolidProbeCategory DrawingChangeStaleCategories =
        VelumSolidProbeCategory.ExportDocumentation;

    private static readonly VelumSolidProbeCategory SaveStaleCategories =
        VelumSolidProbeCategory.Document |
        VelumSolidProbeCategory.PartMaterial |
        VelumSolidProbeCategory.ExportDocumentation |
        VelumSolidProbeCategory.BlankSize;

    /// <summary>true, если повешена подписка на события приложения.</summary>
    internal static bool IsEventSubscriptionActive => _sw != null;

    internal static void Attach(ISwApplication app)
    {
      Detach();
      if (app?.Sw == null)
        return;

      _sw = app.Sw as SldWorks;
      if (_sw == null)
        return;
      _swApp = app;

      _activeModelDocChangeNotify = OnActiveModelDocChangeNotify;
      _sw.ActiveModelDocChangeNotify += _activeModelDocChangeNotify;

      _commandOpenPreNotify = OnCommandOpenPreNotify;
      _sw.CommandOpenPreNotify += _commandOpenPreNotify;

      try
      {
        ModelDoc2 activeDoc = _sw.IActiveDoc2 as ModelDoc2;
        HookModelDoc(activeDoc);
      }
      catch
      {
      }
    }

    /// <summary>Переподписать события активного документа (после старта пульсации и смены документа).</summary>
    internal static void RehookActiveDocument(ISwApplication app)
    {
      if (app?.Sw == null)
        return;

      try
      {
        ModelDoc2 activeDoc = app.Sw.IActiveDoc2 as ModelDoc2;
        HookModelDoc(activeDoc);
      }
      catch
      {
      }
    }

    internal static void Detach()
    {
      UnhookModelDoc();

      if (_sw != null && _activeModelDocChangeNotify != null)
      {
        try
        {
          _sw.ActiveModelDocChangeNotify -= _activeModelDocChangeNotify;
        }
        catch
        {
        }
      }

      if (_sw != null && _commandOpenPreNotify != null)
      {
        try
        {
          _sw.CommandOpenPreNotify -= _commandOpenPreNotify;
        }
        catch
        {
        }
      }

      _activeModelDocChangeNotify = null;
      _commandOpenPreNotify = null;
      _swApp = null;
      _sw = null;
    }

    private static int OnActiveModelDocChangeNotify()
    {
      if (!IsSolidWorksEventsAllowed())
        return 0;

      if (_activeModelDocChangeDepth > 0)
        return 0;

      _activeModelDocChangeDepth++;
      try
      {
        VelumSolidEnvironmentBridge.OnActiveSolidDocumentChanged();
        try
        {
          ModelDoc2 activeDoc = _sw != null ? _sw.IActiveDoc2 as ModelDoc2 : null;
          HookModelDoc(activeDoc);
        }
        catch
        {
        }
      }
      finally
      {
        if (_activeModelDocChangeDepth > 0)
          _activeModelDocChangeDepth--;
      }

      return 0;
    }

    private static int OnCommandOpenPreNotify(int command, int userCommand)
    {
      // Запись в CommandBuffer — только при пульсации (реакция адаптера)
      if (ShouldRecordSolidWorksEvents())
      {
        try
        {
          int id = command != 0 ? command : userCommand;
          VelumSolidCommandBuffer.TryAppendSwCommand(id);
          VelumSolidEnvironmentBridge.NotifySolidCommandBufferChanged();
        }
        catch
        {
        }
      }

      // ClearPartSaveRebuildAbsorb — всегда (нужен для корректной работы штампов геометрии)
      if (IsSolidWorksEventsAllowed())
      {
        VelumExportDocumentationGeometryStampHelper.ClearPartSaveRebuildAbsorb();
      }

      return 0;
    }

    private static void HookModelDoc(ModelDoc2 md)
    {
      UnhookModelDoc();
      if (md == null)
        return;

      _part = md as PartDoc;
      if (_part != null)
      {
        _partRegen = OnPartRegenPostNotify2;
        _part.RegenPostNotify2 += _partRegen;
        _partModify = OnPartModifyNotify;
        _part.ModifyNotify += _partModify;
        _partSavePre = OnPartFileSaveNotify;
        _part.FileSaveNotify += _partSavePre;
        _partSaveAsPre = OnPartFileSaveAsNotify2;
        _part.FileSaveAsNotify2 += _partSaveAsPre;
        _partSavePost = OnPartFileSavePostNotify;
        _part.FileSavePostNotify += _partSavePost;
        try
        {
          VelumExportDocumentationGeometryStampHelper.CaptureFlatPatternFoldSignature(md);
        }
        catch
        {
        }
        return;
      }

      _assy = md as AssemblyDoc;
      if (_assy != null)
      {
        _assyRegen = OnAssyRegenPostNotify2;
        _assy.RegenPostNotify2 += _assyRegen;
        _assyModify = OnAssyModifyNotify;
        _assy.ModifyNotify += _assyModify;
        _assySavePre = OnAssyFileSaveNotify;
        _assy.FileSaveNotify += _assySavePre;
        _assySaveAsPre = OnAssyFileSaveAsNotify2;
        _assy.FileSaveAsNotify2 += _assySaveAsPre;
        _assySavePost = OnAssyFileSavePostNotify;
        _assy.FileSavePostNotify += _assySavePost;
        return;
      }

      _drawing = md as DrawingDoc;
      if (_drawing != null)
      {
        _drawingSavePost = OnDrawingFileSavePostNotify;
        _drawing.FileSavePostNotify += _drawingSavePost;
        _drawingSavePre = OnDrawingFileSaveNotify;
        _drawing.FileSaveNotify += _drawingSavePre;
        _drawingSaveAsPre = OnDrawingFileSaveAsNotify2;
        _drawing.FileSaveAsNotify2 += _drawingSaveAsPre;
        // ModifyNotify у чертежей часто не приходит на размеры/эскизы/виды —
        // дублируем через предметные события листа.
        _drawingModify = OnDrawingRebuildOrDirty;
        _drawing.ModifyNotify += _drawingModify;
        _drawingAddItem = OnDrawingAddItemNotify;
        _drawing.AddItemNotify += _drawingAddItem;
        _drawingDeleteItem = OnDrawingDeleteItemNotify;
        _drawing.DeleteItemNotify += _drawingDeleteItem;
        _drawingDimensionChange = OnDrawingDimensionChangeNotify;
        _drawing.DimensionChangeNotify += _drawingDimensionChange;
        _drawingSketchSolve = OnDrawingSketchSolveNotify;
        _drawing.SketchSolveNotify += _drawingSketchSolve;
        _drawingUndoPost = OnDrawingSheetEdited;
        _drawing.UndoPostNotify += _drawingUndoPost;
        _drawingRedoPost = OnDrawingSheetEdited;
        _drawing.RedoPostNotify += _drawingRedoPost;
        _drawingViewNew = OnDrawingViewNewNotify2;
        _drawing.ViewNewNotify2 += _drawingViewNew;
        _drawingRegenPost = OnDrawingRebuildOrDirty;
        _drawing.RegenPostNotify += _drawingRegenPost;
      }
    }

    private static void UnhookModelDoc()
    {
      if (_part != null)
      {
        if (_partRegen != null)
        {
          try
          {
            _part.RegenPostNotify2 -= _partRegen;
          }
          catch
          {
          }
        }

        if (_partModify != null)
        {
          try
          {
            _part.ModifyNotify -= _partModify;
          }
          catch
          {
          }
        }

        if (_partSavePost != null)
        {
          try
          {
            _part.FileSavePostNotify -= _partSavePost;
          }
          catch
          {
          }
        }

        if (_partSavePre != null)
        {
          try
          {
            _part.FileSaveNotify -= _partSavePre;
          }
          catch
          {
          }
        }

        if (_partSaveAsPre != null)
        {
          try
          {
            _part.FileSaveAsNotify2 -= _partSaveAsPre;
          }
          catch
          {
          }
        }
      }

      _part = null;
      _partRegen = null;
      _partModify = null;
      _partSavePost = null;
      _partSavePre = null;
      _partSaveAsPre = null;

      if (_assy != null)
      {
        if (_assyRegen != null)
        {
          try
          {
            _assy.RegenPostNotify2 -= _assyRegen;
          }
          catch
          {
          }
        }

        if (_assyModify != null)
        {
          try
          {
            _assy.ModifyNotify -= _assyModify;
          }
          catch
          {
          }
        }

        if (_assySavePost != null)
        {
          try
          {
            _assy.FileSavePostNotify -= _assySavePost;
          }
          catch
          {
          }
        }

        if (_assySavePre != null)
        {
          try
          {
            _assy.FileSaveNotify -= _assySavePre;
          }
          catch
          {
          }
        }

        if (_assySaveAsPre != null)
        {
          try
          {
            _assy.FileSaveAsNotify2 -= _assySaveAsPre;
          }
          catch
          {
          }
        }
      }

      _assy = null;
      _assyRegen = null;
      _assyModify = null;
      _assySavePost = null;
      _assySavePre = null;
      _assySaveAsPre = null;

      if (_drawing != null)
      {
        if (_drawingSavePost != null)
        {
          try
          {
            _drawing.FileSavePostNotify -= _drawingSavePost;
          }
          catch
          {
          }
        }

        if (_drawingSavePre != null)
        {
          try
          {
            _drawing.FileSaveNotify -= _drawingSavePre;
          }
          catch
          {
          }
        }

        if (_drawingSaveAsPre != null)
        {
          try
          {
            _drawing.FileSaveAsNotify2 -= _drawingSaveAsPre;
          }
          catch
          {
          }
        }

        if (_drawingModify != null)
        {
          try
          {
            _drawing.ModifyNotify -= _drawingModify;
          }
          catch
          {
          }
        }

        if (_drawingAddItem != null)
        {
          try
          {
            _drawing.AddItemNotify -= _drawingAddItem;
          }
          catch
          {
          }
        }

        if (_drawingDeleteItem != null)
        {
          try
          {
            _drawing.DeleteItemNotify -= _drawingDeleteItem;
          }
          catch
          {
          }
        }

        if (_drawingDimensionChange != null)
        {
          try
          {
            _drawing.DimensionChangeNotify -= _drawingDimensionChange;
          }
          catch
          {
          }
        }

        if (_drawingSketchSolve != null)
        {
          try
          {
            _drawing.SketchSolveNotify -= _drawingSketchSolve;
          }
          catch
          {
          }
        }

        if (_drawingUndoPost != null)
        {
          try
          {
            _drawing.UndoPostNotify -= _drawingUndoPost;
          }
          catch
          {
          }
        }

        if (_drawingRedoPost != null)
        {
          try
          {
            _drawing.RedoPostNotify -= _drawingRedoPost;
          }
          catch
          {
          }
        }

        if (_drawingViewNew != null)
        {
          try
          {
            _drawing.ViewNewNotify2 -= _drawingViewNew;
          }
          catch
          {
          }
        }

        if (_drawingRegenPost != null)
        {
          try
          {
            _drawing.RegenPostNotify -= _drawingRegenPost;
          }
          catch
          {
          }
        }
      }

      _drawing = null;
      _drawingSavePost = null;
      _drawingSavePre = null;
      _drawingSaveAsPre = null;
      _drawingModify = null;
      _drawingAddItem = null;
      _drawingDeleteItem = null;
      _drawingDimensionChange = null;
      _drawingSketchSolve = null;
      _drawingUndoPost = null;
      _drawingRedoPost = null;
      _drawingViewNew = null;
      _drawingRegenPost = null;

      // Смена/закрытие документа: не держать COM-ссылки на детали незавершённого Save сборки.
      _assyStampedParts = null;
    }

    /// <summary>
    /// true, если события SW можно обрабатывать для отслеживания изменений документа.
    /// Требуется готовый контекст ISIDA, но пульсация не обязательна — отслеживание
    /// изменений является самостоятельным свойством системы, а не частью гомеостаза.
    /// </summary>
    private static bool IsSolidWorksEventsAllowed()
    {
      try
      {
        return VelumIsidaHost.IsReady;
      }
      catch
      {
        return false;
      }
    }

    /// <summary>
    /// true, если события SW можно обрабатывать для записи в адаптер (CommandBuffer и т.п.).
    /// Требует активной пульсации — это реакция гомеостаза, а не отслеживание изменений.
    /// </summary>
    private static bool ShouldRecordSolidWorksEvents()
    {
      try
      {
        return GlobalTimer.IsPulsationRunning;
      }
      catch
      {
        return false;
      }
    }

    private static int OnPartRegenPostNotify2(object regeneratingObject)
    {
      if (!IsSolidWorksEventsAllowed())
        return 0;

      // Случай 59: RegenPostNotify2 — чистая перестройка (не правка геометрии).
      // pending не пишем (geometryEdited = false), иначе regen сборки каскадом ложно
      // зажигает «DXF устарел» и зацикливает экспорт.
      NotifyPartGeometryModifiedForCurrentDocument(geometryEdited: false);
      VelumSolidProbeRefreshPlanner.MarkStale(RegenStaleCategories | VelumSolidProbeCategory.ExportDocumentation);

      // Принудительное обновление штампов вне пульсации
      VelumSolidEnvironmentBridge.RefreshMetricsOffPulse(VelumSolidProbeCategory.ExportDocumentation);

      return 0;
    }

    private static int OnAssyRegenPostNotify2(object regeneratingObject)
    {
      if (!IsSolidWorksEventsAllowed())
        return 0;

      // Случай 59: regen сборки — перестройка компонентов каскадом, не правка геометрии.
      // pending не пишем (geometryEdited = false) и не обходим дерево компонентов:
      // «Обновить» поднимает GetUpdateStamp у всех деталей, а форс pending (Случай 56)
      // превратил бы это в ложное устаревание и бесконечный цикл. Genuine-правка в
      // контексте сборки покрыта Modify (edit-target) и Save-обходом (Случай 41).
      NotifyPartGeometryModifiedForCurrentDocument(geometryEdited: false);
      VelumSolidProbeRefreshPlanner.MarkStale(RegenStaleCategories | VelumSolidProbeCategory.ExportDocumentation);
      // «Обновить» сборки — триггер пересбора пробы *.flist (состав мог измениться). Скан дорогой,
      // поэтому выполняется только по этому событию и по Save, но не на «тихой» пульсации.
      VelumSolidProbeRefreshPlanner.MarkStale(VelumSolidProbeCategory.AssemblyPrintList);
      return 0;
    }

    private static int OnPartModifyNotify()
    {
      if (!IsSolidWorksEventsAllowed())
        return 0;

      NotifyPartGeometryModifiedForCurrentDocument(geometryEdited: true);
      VelumSolidProbeRefreshPlanner.MarkStale(ModifyStaleCategories);

      // Принудительное обновление штампов вне пульсации
      VelumSolidEnvironmentBridge.RefreshMetricsOffPulse(VelumSolidProbeCategory.ExportDocumentation);

      return 0;
    }

    private static int OnAssyModifyNotify()
    {
      if (!IsSolidWorksEventsAllowed())
        return 0;

      NotifyPartGeometryModifiedForCurrentDocument(geometryEdited: true);
      VelumSolidProbeRefreshPlanner.MarkStale(ModifyStaleCategories);
      return 0;
    }

    private static int OnDrawingAddItemNotify(int entityType, string itemName)
    {
      return OnDrawingSheetEdited();
    }

    private static int OnDrawingDeleteItemNotify(int entityType, string itemName)
    {
      return OnDrawingSheetEdited();
    }

    private static int OnDrawingDimensionChangeNotify(object displayDim)
    {
      return OnDrawingSheetEdited();
    }

    private static int OnDrawingViewNewNotify2(object viewBeingAdded)
    {
      return OnDrawingSheetEdited();
    }

    private static int OnDrawingSketchSolveNotify(string featName)
    {
      return OnDrawingRebuildOrDirty();
    }

    /// <summary>
    /// Rebuild / dirty: pending только если токен листа сдвинулся.
    /// Save детали перестраивает виды — без этого PDF и DXF гоняют друг друга.
    /// </summary>
    private static int OnDrawingRebuildOrDirty()
    {
      return OnDrawingContentChanged(explicitSheetEdit: false);
    }

    private static int OnDrawingSheetEdited()
    {
      return OnDrawingContentChanged(explicitSheetEdit: true);
    }

    private static int OnDrawingContentChanged(bool explicitSheetEdit)
    {
      if (!IsSolidWorksEventsAllowed())
        return 0;

      try
      {
        ModelDoc2 drawing = _drawing as ModelDoc2;
        if (drawing != null)
        {
          if (explicitSheetEdit)
            VelumExportDocumentationGeometryStampHelper.NotifyDrawingSheetEdited(drawing);
          else
            VelumExportDocumentationGeometryStampHelper.NotifyDrawingModified(drawing);
        }
      }
      catch
      {
      }

      VelumSolidProbeRefreshPlanner.MarkStale(DrawingChangeStaleCategories);
      return 0;
    }

    private static int OnPartFileSaveNotify(string fileName)
    {
      if (!IsSolidWorksEventsAllowed())
        return 0;
      if (!IsNativePartOrAssemblySavePath(fileName, ".sldprt"))
        return 0;

      VelumExportDocumentationGeometryStampHelper.BeginPartSave(_part as ModelDoc2);
      VelumNeedDrawingOnSaveCoordinator.TryEnsureBeforeSaveIfEligible(_part as ModelDoc2);
      return 0;
    }

    private static int OnPartFileSaveAsNotify2(string fileName)
    {
      if (!IsSolidWorksEventsAllowed())
        return 0;
      if (!IsNativePartOrAssemblySavePath(fileName, ".sldprt"))
        return 0;

      VelumExportDocumentationGeometryStampHelper.BeginPartSave(_part as ModelDoc2);
      VelumNeedDrawingOnSaveCoordinator.TryEnsureBeforeSaveIfEligible(_part as ModelDoc2);
      return 0;
    }

    private static int OnAssyFileSaveNotify(string fileName)
    {
      if (!IsSolidWorksEventsAllowed())
        return 0;
      if (!IsNativePartOrAssemblySavePath(fileName, ".sldasm"))
        return 0;

      VelumNeedDrawingOnSaveCoordinator.TryEnsureBeforeSaveIfEligible(_assy as ModelDoc2);
      StampDirtyAssemblyComponentsForSave();
      return 0;
    }

    private static int OnAssyFileSaveAsNotify2(string fileName)
    {
      if (!IsSolidWorksEventsAllowed())
        return 0;
      if (!IsNativePartOrAssemblySavePath(fileName, ".sldasm"))
        return 0;

      VelumNeedDrawingOnSaveCoordinator.TryEnsureBeforeSaveIfEligible(_assy as ModelDoc2);
      StampDirtyAssemblyComponentsForSave();
      return 0;
    }

    private static int OnPartFileSavePostNotify(int saveType, string fileName)
    {
      try
      {
        if (!IsSolidWorksEventsAllowed())
          return 0;

        try
        {
          ModelDoc2 part = _part as ModelDoc2;
          if (part != null &&
              VelumExportDocumentationGeometryStampHelper.NotifyPartSaved(part))
          {
            VelumSolidProbeRefreshPlanner.MarkStale(VelumSolidProbeCategory.ExportDocumentation);
            // Принудительное обновление при сохранении
            VelumSolidEnvironmentBridge.RefreshMetricsOffPulse(VelumSolidProbeCategory.ExportDocumentation);
            // синхронизация зеркал реестра сразу после обновления штампов
            VelumProductRegistryExportMetaSync.TrySyncStampsAfterSave(part);
          }
        }
        catch
        {
        }

        VelumSolidProbeRefreshPlanner.MarkStale(SaveStaleCategories);
        return OnModelFileSavePostNotify(_part as ModelDoc2, fileName);
      }
      finally
      {
        VelumExportDocumentationGeometryStampHelper.EndPartSave();
      }
    }

    private static int OnAssyFileSavePostNotify(int saveType, string fileName)
    {
      if (!IsSolidWorksEventsAllowed())
        return 0;

      VelumSolidProbeRefreshPlanner.MarkStale(SaveStaleCategories);
      // Save сборки — триггер пересбора пробы *.flist (файл и состав могли измениться).
      VelumSolidProbeRefreshPlanner.MarkStale(VelumSolidProbeCategory.AssemblyPrintList);
      // синхронизация зеркал в реестре
      VelumProductRegistryExportMetaSync.TrySyncStampsAfterSave(_assy as ModelDoc2);
      // FLIST-зеркало: при сохранении сборки снимаем снимок наличия файла пакетной
      // печати и расхождения его состава с составом сборки (closed-скан читает зеркало).
      Velum.UI.ProductRegistry.VelumProductRegistryFlistMirrorSync
          .TrySyncAfterSave(_assy as ModelDoc2);
      // Save сборки: в изменённых компонентах pending дописан до Save (OnAssyFileSaveNotify),
      // но FileSavePostNotify приходит только на саму сборку — зеркала детей в items.json
      // обгоняем вручную (иначе closed-область флот-сканера не увидит устаревшие DXF, E68).
      ModelDoc2[] stampedParts = _assyStampedParts;
      _assyStampedParts = null;
      if (stampedParts != null)
      {
        for (int i = 0; i < stampedParts.Length; i++)
        {
          try
          {
            VelumProductRegistryExportMetaSync.TrySyncStampsAfterSave(stampedParts[i]);
          }
          catch
          {
          }
        }
      }

      return OnModelFileSavePostNotify(_assy as ModelDoc2, fileName);
    }

    private static int OnDrawingFileSaveNotify(string fileName)
    {
      // SaveAs PDF тоже шлёт save-события — не путать с сохранением SLDDRW.
      if (!IsNativeDrawingSavePath(fileName))
        return 0;

      if (!IsSolidWorksEventsAllowed())
        return 0;

      VelumExportDocumentationGeometryStampHelper.BeginDrawingSave();
      return 0;
    }

    private static int OnDrawingFileSaveAsNotify2(string fileName)
    {
      if (!IsNativeDrawingSavePath(fileName))
        return 0;

      if (!IsSolidWorksEventsAllowed())
        return 0;

      VelumExportDocumentationGeometryStampHelper.BeginDrawingSave();
      return 0;
    }

    private static int OnDrawingFileSavePostNotify(int saveType, string fileName)
    {
      if (!IsNativeDrawingSavePath(fileName))
      {
        VelumSolidProbeRefreshPlanner.MarkStale(SaveStaleCategories);


        return OnModelFileSavePostNotify(_drawing as ModelDoc2, fileName);
      }

      if (!IsSolidWorksEventsAllowed())
      {
        VelumExportDocumentationGeometryStampHelper.EndDrawingSave();
        return 0;
      }

      try
      {
        ModelDoc2 drawing = _drawing as ModelDoc2;
        if (drawing != null &&
            VelumExportDocumentationGeometryStampHelper.NotifyDrawingSaved(drawing))
        {
          // Ложный pending от Save после PDF-экспорта снят — пересобрать метрику.
          VelumSolidProbeRefreshPlanner.MarkStale(DrawingChangeStaleCategories);
          // синхронизация зеркал в реестре
          VelumProductRegistryExportMetaSync.TrySyncStampsAfterSave(drawing);
        }

        VelumDrawingPathSavePropagator.TryPropagateFromSavedDrawing(_sw, drawing);
      }
      catch
      {
      }
      finally
      {
        VelumExportDocumentationGeometryStampHelper.EndDrawingSave();
      }

      VelumSolidProbeRefreshPlanner.MarkStale(SaveStaleCategories);
      return OnModelFileSavePostNotify(_drawing as ModelDoc2, fileName);
    }

    /// <summary>
    /// true для сохранения самого чертежа (.slddrw). SaveAs в PDF/другие форматы — false:
    /// иначе Begin/EndDrawingSave и NotifyDrawingSaved срывают absorb штампов после экспорта.
    /// </summary>
    private static bool IsNativeDrawingSavePath(string fileName)
    {
      return VelumSolidWorksSaveFileNameHelper.IsNativeSavePath(fileName, ".slddrw");
    }

    private static bool IsNativePartOrAssemblySavePath(string fileName, string expectedExtension)
    {
      return VelumSolidWorksSaveFileNameHelper.IsNativeSavePath(fileName, expectedExtension);
    }

    private static int OnModelFileSavePostNotify(ModelDoc2 modelDoc, string fileName)
    {
      try
      {
        // Служебное свойство связи с 1С — после сохранения, когда документ разблокирован.
        // Работает независимо от состояния пульсации. Только для деталей и сборок, не для чертежей.
        // Пишем лишь при нативном сохранении: FileSavePostNotify приходит и на экспорт
        // (Save As → DXF/PDF), а запись свойства в этот момент рвёт PropertyManager экспорта.
        try
        {
          int docType = modelDoc.GetType();
          string nativeExtension =
              docType == (int)swDocumentTypes_e.swDocPART ? ".sldprt" :
              docType == (int)swDocumentTypes_e.swDocASSEMBLY ? ".sldasm" : null;

          if (nativeExtension != null &&
              VelumSolidWorksSaveFileNameHelper.IsNativeSavePath(fileName, nativeExtension))
          {
            // Временный файл детали-шаблона (вставка в сборку как виртуальной) — не пишем
            // ExternalId: имя временного файла — случайный GUID и не должно «залипать»
            // в виртуальном компоненте. Нормальный ExternalId запишется при сохранении
            // под обычным именем.
            if (docType == (int)swDocumentTypes_e.swDocPART &&
                Velum.UI.DocumentTemplates.VelumTemplateCatalogRules.IsTemporaryTemplatePartPath(
                    fileName, System.IO.Path.GetTempPath()))
            {
              Logger.Info(
                  "Velum bomMirror: ExternalId пропущен для временного файла шаблона \"" + fileName + "\"");
            }
            else
            {
              Velum.UI.AssemblyRegistry.VelumAssemblyBomMirrorCoordinator.EnsureExternalIdProperty(modelDoc);
              // ExternalId = финальное имя сохранённого файла, если поле пустое.
              // После записи файла на диск: предложенное автопоиском имя оператор мог изменить.
              Velum.UI.AssemblyRegistry.VelumAssemblyBomMirrorCoordinator
                  .FillExternalIdWithFileNameIfEmpty(modelDoc, fileName);
            }
          }
        }
        catch
        {
          // Ignore.
        }

        VelumFileNameSequenceState.TryLearnFromSavedDocument(modelDoc, fileName);
        VelumMaterialSequenceState.TryLearnFromSavedDocument(modelDoc, fileName);
        // id3 / AA 40: материал сразу после Save Part (рецепт — ручная починка по триггеру).
        VelumMaterialAssignOnSaveCoordinator.TryAssignAfterSaveIfEligible(modelDoc, fileName);
        // Ссылки габарита заготовки (Толщина/Ширина/Длина) здесь НЕ чинятся:
        // это делает рефлекс-мотор-рецепт ensure_blank_size_property_links (как для листовых).
        // BOM mirror: зеркалирование состава/свойств при сохранении.
        string ext = null;
        try { ext = System.IO.Path.GetExtension(fileName); } catch { }
        if (string.Equals(ext, ".sldasm", StringComparison.OrdinalIgnoreCase))
        {
          VelumAssemblyBomMirrorCoordinator.TryMirrorSavedAssembly(modelDoc, fileName);
          // BOM structure: зеркалирование состава (только прямые дети) — строго
          // после карточек: для строк структуры нужны ExternalId детей из bomMirror.json.
          VelumAssemblyBomStructureCoordinator.TryMirrorSavedAssemblyStructure(modelDoc, fileName);
        }
        else if (string.Equals(ext, ".sldprt", StringComparison.OrdinalIgnoreCase))
        {
          VelumAssemblyBomMirrorCoordinator.TryMirrorSavedPart(modelDoc, fileName);
        }
        VelumProductRegistryExportMetaSync.TrySyncOpenDocumentFromDisk(modelDoc);

        // Сохранение может дать документу путь впервые (SaveAs нового файла) —
        // ActiveModelDocChangeNotify при этом не приходит. Пересинхронизировать
        // область скана целостности, чтобы closed-область не осталась устаревшей.
        VelumProductRegistryIntegrityScheduler.NotifyOpenDocumentsScopeChanged();
      }
      catch
      {
      }

      return 0;
    }

    /// <summary>
    /// Перенаправляет событие Modify/Regen на активную деталь (или edit-target сборки).
    /// <paramref name="geometryEdited"/> — true для Modify (genuine-правка, pending пишем),
    /// false для Regen (чистая перестройка, pending не пишем — Случай 59).
    /// </summary>
    private static void NotifyPartGeometryModifiedForCurrentDocument(bool geometryEdited)
    {
      if (_part != null)
      {
        VelumExportDocumentationGeometryStampHelper.NotifyPartGeometryModified(_part as ModelDoc2, geometryEdited);
        return;
      }

      if (_assy == null)
        return;

      try
      {
        object target = _assy.GetEditTarget();
        if (target is ModelDoc2 targetMd)
          VelumExportDocumentationGeometryStampHelper.NotifyPartGeometryModified(targetMd, geometryEdited);
      }
      catch
      {
      }
    }

    /// <summary>
    /// Save / «Обновить» активной сборки: дожимает DXF pending-штамп в изменённых компонентах
    /// (значок «светофор») и запоминает их для синхронизации зеркал реестра после Save.
    /// Только на событии Save/Update — на пульсе обход дерева не выполняется (E10).
    /// </summary>
    private static void StampDirtyAssemblyComponentsForSave()
    {
      try
      {
        AssemblyDoc assy = _assy;
        if (assy == null)
          return;

        IReadOnlyList<ModelDoc2> stamped =
            VelumExportDocumentationGeometryStampHelper.StampDirtyAssemblyComponents(assy);
        if (stamped.Count > 0)
          _assyStampedParts = new List<ModelDoc2>(stamped).ToArray();
      }
      catch
      {
      }
    }
  }
}
