using System.Collections.Generic;
using Velum.ReactiveCore;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Регресс инкрементального съёма CadOps-истории (случай 121, <c>DEBUG_CASEBOOK_3.md</c>):
  /// съём по требованию обязан дописывать <b>новые</b> операции, а не отказываться при
  /// непустом логе. Старая реализация звала <see cref="CadSessionCapture.CaptureFullHistoryOnUiThread"/>,
  /// а тот выходил при <c>OperationCount &gt; 0</c>: после первого «Отправить» (эскиз)
  /// вытяжка не записывалась, и дедуп по сигнатуре честно отвечал «тот же набор операций».
  /// </summary>
  public class CadIncrementalCaptureRulesTests
  {
    /// <summary>Дерево после первого «Отправить»: только эскиз.</summary>
    private static readonly List<string> SketchOnly = new List<string> { "sketch.create" };

    /// <summary>Дерево после вытяжки: эскиз + фича.</summary>
    private static readonly List<string> SketchPlusExtrude =
        new List<string> { "sketch.create", "feature.extrude" };

    /// <summary>
    /// Главный регресс: эскиз уже в логе, появилась вытяжка — вытяжка обязана быть выбрана.
    /// До правки съём вообще не доходил до записи.
    /// </summary>
    [Fact]
    public void SelectNewOperationIndices_AfterSketchWritten_SelectsExtrude()
    {
      List<int> result = CadIncrementalCaptureRules.SelectNewOperationIndices(SketchPlusExtrude, SketchOnly);

      Assert.Equal(new List<int> { 1 }, result);
    }

    /// <summary>
    /// Повторный вызов при неизменном дереве ничего не добавляет — иначе эскиз
    /// записался бы дважды и сломал порядок.
    /// </summary>
    [Fact]
    public void SelectNewOperationIndices_TreeUnchanged_SelectsNothing()
    {
      List<int> result = CadIncrementalCaptureRules.SelectNewOperationIndices(SketchPlusExtrude, SketchPlusExtrude);

      Assert.Empty(result);
    }

    /// <summary>Пустой лог (первое нажатие) — снимается всё дерево.</summary>
    [Fact]
    public void SelectNewOperationIndices_EmptyLog_SelectsAll()
    {
      List<int> result = CadIncrementalCaptureRules.SelectNewOperationIndices(SketchPlusExtrude, new List<string>());

      Assert.Equal(new List<int> { 0, 1 }, result);
    }

    /// <summary>
    /// Два эскиза с двумя фичами: после первого «Отправить» (эскиз + вытяжка)
    /// дописывается хвост — второй эскиз и его фича, в порядке дерева.
    /// </summary>
    [Fact]
    public void SelectNewOperationIndices_SecondSketchAndFeature_SelectsTailInTreeOrder()
    {
      var tree = new List<string>
      {
        "sketch.create", "feature.extrude", "sketch.create", "feature.extrude"
      };
      var written = new List<string> { "sketch.create", "feature.extrude" };

      List<int> result = CadIncrementalCaptureRules.SelectNewOperationIndices(tree, written);

      Assert.Equal(new List<int> { 2, 3 }, result);
    }

    /// <summary>
    /// Оператор удалил середину дерева: хвост не переснимается, чтобы не нарушать
    /// порядок записанных операций (§3.2). Снимается только то, что встало после расхождения.
    /// </summary>
    [Fact]
    public void SelectNewOperationIndices_TreeDivergedInMiddle_SelectsOnlyTail()
    {
      var tree = new List<string> { "sketch.create", "feature.cut" };
      var written = new List<string> { "sketch.create", "feature.extrude" };

      List<int> result = CadIncrementalCaptureRules.SelectNewOperationIndices(tree, written);

      Assert.Equal(new List<int> { 1 }, result);
    }

    /// <summary>
    /// Дерево стало короче лога (операцию удалили) — дописывать нечего:
    /// повторная запись старых операций сдвинула бы порядок.
    /// </summary>
    [Fact]
    public void SelectNewOperationIndices_TreeShorterThanLog_SelectsNothing()
    {
      List<int> result = CadIncrementalCaptureRules.SelectNewOperationIndices(SketchOnly, SketchPlusExtrude);

      Assert.Empty(result);
    }

    /// <summary>Вырез после эскиза — обычная фича, выбирается наравне с вытяжкой.</summary>
    [Fact]
    public void SelectNewOperationIndices_CutFeature_IsSelected()
    {
      var tree = new List<string> { "sketch.create", "feature.cut" };

      List<int> result = CadIncrementalCaptureRules.SelectNewOperationIndices(tree, SketchOnly);

      Assert.Equal(new List<int> { 1 }, result);
    }

    /// <summary>Общий отрезок считается поэлементно: расхождение в начале обнуляет его.</summary>
    [Fact]
    public void CommonPrefixLength_DifferentFirstOp_ReturnsZero()
    {
      var tree = new List<string> { "feature.extrude" };
      var written = new List<string> { "sketch.create" };

      Assert.Equal(0, CadIncrementalCaptureRules.CommonPrefixLength(tree, written));
    }

    /// <summary>Общий отрезок не может быть длиннее более короткой последовательности.</summary>
    [Fact]
    public void CommonPrefixLength_LongerLog_StopsAtTreeLength()
    {
      var tree = new List<string> { "sketch.create" };
      var written = new List<string> { "sketch.create", "feature.extrude" };

      Assert.Equal(1, CadIncrementalCaptureRules.CommonPrefixLength(tree, written));
    }

    /// <summary>
    /// Привязка «фича → её эскиз»: эскиз уже снят на прошлом заходе, его Id берётся из лога.
    /// Без этого вытяжка осталась бы без <c>from</c> и была пропущена.
    /// </summary>
    [Fact]
    public void ResolveWrittenSketchId_ReturnsIdByOrdinal()
    {
      var ids = new List<string> { "sk_001", "sk_002" };

      Assert.Equal("sk_001", CadIncrementalCaptureRules.ResolveWrittenSketchId(ids, 1));
      Assert.Equal("sk_002", CadIncrementalCaptureRules.ResolveWrittenSketchId(ids, 2));
    }

    /// <summary>Номер вне списка — пустая строка, а не исключение.</summary>
    [Fact]
    public void ResolveWrittenSketchId_OutOfRange_ReturnsEmpty()
    {
      var ids = new List<string> { "sk_001" };

      Assert.Equal(string.Empty, CadIncrementalCaptureRules.ResolveWrittenSketchId(ids, 2));
      Assert.Equal(string.Empty, CadIncrementalCaptureRules.ResolveWrittenSketchId(ids, 0));
      Assert.Equal(string.Empty, CadIncrementalCaptureRules.ResolveWrittenSketchId(null, 1));
    }

    /// <summary>
    /// Отпечаток геометрии назначается последней новой операции (и до записи в лог —
    /// AppendOperation сериализует запись сразу, E194).
    /// </summary>
    [Fact]
    public void ResolveFingerprintCarrierIndex_ReturnsLastNewOperation()
    {
      Assert.Equal(2, CadIncrementalCaptureRules.ResolveFingerprintCarrierIndex(new List<int> { 0, 1, 2 }));
      Assert.Equal(1, CadIncrementalCaptureRules.ResolveFingerprintCarrierIndex(new List<int> { 1 }));
    }

    /// <summary>Новых операций нет — отпечаток некуда назначать.</summary>
    [Fact]
    public void ResolveFingerprintCarrierIndex_Empty_ReturnsMinusOne()
    {
      Assert.Equal(-1, CadIncrementalCaptureRules.ResolveFingerprintCarrierIndex(new List<int>()));
      Assert.Equal(-1, CadIncrementalCaptureRules.ResolveFingerprintCarrierIndex(null));
    }
  }
}