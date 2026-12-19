using System.Collections.Generic;
using Velum.ReactiveCore;
using Xunit;

namespace Velum.ReactiveCore.Tests
{
  /// <summary>
  /// Регресс гейта пуша токенов CadOps (случай 119, <c>DEBUG_CASEBOOK_3.md</c>):
  /// дедуп обязан смотреть на <b>содержимое</b> набора операций, а не на факт «уже было
  /// нажатие». Старая реализация держала флаг «отправлено один раз на сессию» и не сбрасывала
  /// его, из-за чего второе нажатие «Отправить» в той же сессии возвращало тот же imageId —
  /// сценарий «эскиз → Отправить → вытяжка → Отправить» не мог дать второй образ.
  /// </summary>
  public class CadOpsPushGuardTests
  {
    /// <summary>Токены эскиза — первый шаг обучения.</summary>
    private static readonly string[] SketchTokens =
        { "cad.plane.front", "cad.sketch.create" };

    /// <summary>Токены эскиза + вытяжки — второй шаг той же сессии.</summary>
    private static readonly string[] SketchPlusExtrude =
        { "cad.plane.front", "cad.sketch.create", "cad.feature.extrude" };

    /// <summary>
    /// Главный регресс: изменённый набор операций проходит даже после успешного пуша.
    /// До правки именно этот случай блокировался флагом «навсегда».
    /// </summary>
    [Fact]
    public void MarkPushed_ThenDifferentTokens_IsNotDuplicate()
    {
      var guard = new CadOpsPushGuard();

      guard.MarkPushed(SketchTokens);

      Assert.False(guard.IsDuplicate(SketchPlusExtrude),
          "изменённый набор операций обязан проходить: это новый шаг обучения");
    }

    /// <summary>
    /// Защита от дублей сохранена: идентичный набор (двойной клик, повторный пуш) пропускается.
    /// </summary>
    [Fact]
    public void MarkPushed_ThenSameTokens_IsDuplicate()
    {
      var guard = new CadOpsPushGuard();

      guard.MarkPushed(SketchTokens);

      Assert.True(guard.IsDuplicate(SketchTokens),
          "идентичный набор операций обязан пропускаться: иначе дубли на двойной клик");
    }

    /// <summary>
    /// До первого пуша дедуп не срабатывает — первое нажатие никогда не блокируется.
    /// </summary>
    [Fact]
    public void BeforeAnyPush_IsNotDuplicate()
    {
      var guard = new CadOpsPushGuard();

      Assert.False(guard.IsDuplicate(SketchTokens));
      Assert.Null(guard.LastSignature);
    }

    /// <summary>
    /// Сброс на новой сессии: набор прошлой сессии не должен блокировать новую.
    /// </summary>
    [Fact]
    public void Reset_AfterMarkPushed_IsNotDuplicate()
    {
      var guard = new CadOpsPushGuard();
      guard.MarkPushed(SketchTokens);

      guard.Reset();

      Assert.Null(guard.LastSignature);
      Assert.False(guard.IsDuplicate(SketchTokens),
          "новая сессия обязана начинать с чистого гейта");
    }

    /// <summary>
    /// Порядок токенов значим: тот же состав в ином порядке — другой набор.
    /// От порядка зависит ключ provenance и pattern лога исходов.
    /// </summary>
    [Fact]
    public void SignatureOf_DifferentOrder_IsDifferentSignature()
    {
      string forward = CadOpsPushGuard.SignatureOf(SketchTokens);
      string reversed = CadOpsPushGuard.SignatureOf(
          new[] { "cad.sketch.create", "cad.plane.front" });

      Assert.NotEqual(forward, reversed);
    }

    /// <summary>
    /// Пустые и пробельные токены отбрасываются: набор не меняется, если добавить мусор.
    /// </summary>
    [Fact]
    public void SignatureOf_IgnoresBlankTokens()
    {
      string clean = CadOpsPushGuard.SignatureOf(SketchTokens);
      string withBlanks = CadOpsPushGuard.SignatureOf(
          new[] { "cad.plane.front", "   ", null, "cad.sketch.create" });

      Assert.Equal(clean, withBlanks);
    }

    /// <summary>
    /// Границы: пустой и null-вход дают пустую сигнатуру и не бросают исключение.
    /// </summary>
    [Fact]
    public void SignatureOf_NullOrEmpty_ReturnsEmptyString()
    {
      Assert.Equal(string.Empty, CadOpsPushGuard.SignatureOf(null));
      Assert.Equal(string.Empty, CadOpsPushGuard.SignatureOf(new List<string>()));
    }

    /// <summary>
    /// Полный сценарий из ТЗ: эскиз → Отправить → вытяжка → Отправить.
    /// Два разных набора — два разрешённых пуша; повтор первого — пропуск.
    /// </summary>
    [Fact]
    public void FullSession_SecondStepPasses_RepeatSkipped()
    {
      var guard = new CadOpsPushGuard();

      // Первое нажатие: эскиз.
      Assert.False(guard.IsDuplicate(SketchTokens));
      guard.MarkPushed(SketchTokens);

      // Повторное нажатие без новых операций — пропуск.
      Assert.True(guard.IsDuplicate(SketchTokens));

      // Оператор сделал вытяжку и нажал снова — обязан пройти.
      Assert.False(guard.IsDuplicate(SketchPlusExtrude));
      guard.MarkPushed(SketchPlusExtrude);

      // И повтор уже второго набора тоже пропускается.
      Assert.True(guard.IsDuplicate(SketchPlusExtrude));
    }
  }
}