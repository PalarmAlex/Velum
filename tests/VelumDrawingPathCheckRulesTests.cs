using Velum.ReactiveCore.Export;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Регресс-тесты случая 94 (CB3): экспорт PDF из чертежа, созданного вне Velum, не снимал
  /// «Плохо» по <c>Velum.Solid.Pdf.DrawingPathAvailable</c>, пока оператор не нажимал «Сохранить».
  /// Корень — контур экспорта не вызывал <c>VelumDrawingPathSavePropagator</c>, поэтому у
  /// источников чертежа свойство «путь чертежа» оставалось пустым. Правила ниже фиксируют,
  /// что незаполненное свойство отличимо от заполненного, но чужого пути: первый случай
  /// контур, умеющий зафиксировать путь сам, обязан дописать его.
  /// </summary>
  public class VelumDrawingPathCheckRulesTests
  {
    private const string Drawing = @"Z:\03_Производство\ИЗДЕЛИЯ\010.023.009\010.023.009 - Лист.slddrw";

    // ── Случай 94: чертёж вне Velum → у источника свойство пустое ──

    [Fact]
    public void Evaluate_SourcePropertyEmpty_NotUsableButPathNotSet()
    {
      VelumDrawingPathCheckRules.DrawingPathCheckResult result =
          VelumDrawingPathCheckRules.Evaluate(
              storedPath: string.Empty,
              expectedDrawingPath: Drawing,
              fileExists: true,
              samePath: false);

      Assert.False(result.Usable);
      Assert.True(result.PathNotSet);
      Assert.Equal(VelumDrawingPathCheckRules.ReasonEmpty, result.Reason);
    }

    [Fact]
    public void Evaluate_WhitespaceSourceProperty_TreatedAsEmpty()
    {
      VelumDrawingPathCheckRules.DrawingPathCheckResult result =
          VelumDrawingPathCheckRules.Evaluate(
              storedPath: "   ",
              expectedDrawingPath: Drawing,
              fileExists: true,
              samePath: false);

      Assert.False(result.Usable);
      Assert.True(result.PathNotSet);
      Assert.Equal(VelumDrawingPathCheckRules.ReasonEmpty, result.Reason);
    }

    [Fact]
    public void Evaluate_NullSourceProperty_NotUsableAndNotSet()
    {
      VelumDrawingPathCheckRules.DrawingPathCheckResult result =
          VelumDrawingPathCheckRules.Evaluate(
              storedPath: null,
              expectedDrawingPath: Drawing,
              fileExists: false,
              samePath: false);

      Assert.False(result.Usable);
      Assert.True(result.PathNotSet);
      Assert.Equal(VelumDrawingPathCheckRules.ReasonEmpty, result.Reason);
    }

    // ── Заполненное, но чужое значение — реальное расхождение, а не «пусто» ──

    [Fact]
    public void Evaluate_SourcePointsToOtherDrawing_NotUsableAndNotSet()
    {
      VelumDrawingPathCheckRules.DrawingPathCheckResult result =
          VelumDrawingPathCheckRules.Evaluate(
              storedPath: @"Z:\03_Производство\ИЗДЕЛИЯ\010.023.009\ДРУГОЙ.slddrw",
              expectedDrawingPath: Drawing,
              fileExists: true,
              samePath: false);

      Assert.False(result.Usable);
      Assert.False(result.PathNotSet);
      Assert.Equal(VelumDrawingPathCheckRules.ReasonPathMismatch, result.Reason);
    }

    [Fact]
    public void Evaluate_StoragePathMissing_NotUsableAndNotSet()
    {
      VelumDrawingPathCheckRules.DrawingPathCheckResult result =
          VelumDrawingPathCheckRules.Evaluate(
              storedPath: Drawing,
              expectedDrawingPath: Drawing,
              fileExists: false,
              samePath: true);

      Assert.False(result.Usable);
      Assert.False(result.PathNotSet);
      Assert.Equal(VelumDrawingPathCheckRules.ReasonMissingFile, result.Reason);
    }

    // ── Норма: путь задан, файл есть, совпадает ──

    [Fact]
    public void Evaluate_PathMatchesUsable()
    {
      VelumDrawingPathCheckRules.DrawingPathCheckResult result =
          VelumDrawingPathCheckRules.Evaluate(
              storedPath: Drawing,
              expectedDrawingPath: Drawing,
              fileExists: true,
              samePath: true);

      Assert.True(result.Usable);
      Assert.False(result.PathNotSet);
      Assert.Equal(string.Empty, result.Reason);
      Assert.Equal(Drawing, result.StoredPath);
    }

    [Fact]
    public void Evaluate_ExpectedPathUnknown_UsableWhenFileExists()
    {
      // Пустой ожидаемый путь — проверка «свойство вообще пригодно», сравнение не выполняется.
      VelumDrawingPathCheckRules.DrawingPathCheckResult result =
          VelumDrawingPathCheckRules.Evaluate(
              storedPath: Drawing,
              expectedDrawingPath: string.Empty,
              fileExists: true,
              samePath: false);

      Assert.True(result.Usable);
      Assert.False(result.PathNotSet);
    }

    // ── NeedsWrite: контур экспорта/рецепт обязан дописать путь именно в этих случаях ──

    [Fact]
    public void NeedsWrite_EmptyProperty_WriteRequired()
    {
      VelumDrawingPathCheckRules.DrawingPathCheckResult result =
          VelumDrawingPathCheckRules.Evaluate(
              storedPath: string.Empty,
              expectedDrawingPath: Drawing,
              fileExists: true,
              samePath: false);

      Assert.True(VelumDrawingPathCheckRules.NeedsWrite(result));
    }

    [Fact]
    public void NeedsWrite_StaleOrMismatchedPath_WriteRequired()
    {
      VelumDrawingPathCheckRules.DrawingPathCheckResult mismatch =
          VelumDrawingPathCheckRules.Evaluate(
              storedPath: @"Z:\other\ДРУГОЙ.slddrw",
              expectedDrawingPath: Drawing,
              fileExists: true,
              samePath: false);

      VelumDrawingPathCheckRules.DrawingPathCheckResult missing =
          VelumDrawingPathCheckRules.Evaluate(
              storedPath: Drawing,
              expectedDrawingPath: Drawing,
              fileExists: false,
              samePath: true);

      Assert.True(VelumDrawingPathCheckRules.NeedsWrite(mismatch));
      Assert.True(VelumDrawingPathCheckRules.NeedsWrite(missing));
    }

    [Fact]
    public void NeedsWrite_UsablePath_NoWriteRequired()
    {
      VelumDrawingPathCheckRules.DrawingPathCheckResult result =
          VelumDrawingPathCheckRules.Evaluate(
              storedPath: Drawing,
              expectedDrawingPath: Drawing,
              fileExists: true,
              samePath: true);

      Assert.False(VelumDrawingPathCheckRules.NeedsWrite(result));
    }

    [Fact]
    public void NeedsWrite_DefaultResult_NoWriteRequired()
    {
      // Значение по умолчанию struct'ы: Usable=false → запись нужна (путь ещё не проверен).
      VelumDrawingPathCheckRules.DrawingPathCheckResult result =
          new VelumDrawingPathCheckRules.DrawingPathCheckResult();

      Assert.False(result.Usable);
      Assert.True(VelumDrawingPathCheckRules.NeedsWrite(result));
    }
  }
}