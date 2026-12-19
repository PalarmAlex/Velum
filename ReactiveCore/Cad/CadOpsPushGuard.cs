using System.Collections.Generic;

namespace Velum.ReactiveCore
{
  /// <summary>
  /// Гейт повторного пуша токенов CadOps в канал движка (защита от дублей).
  /// </summary>
  /// <remarks>
  /// Дедуп выполняется по <b>содержимому</b> набора операций, а не по факту «уже было нажатие».
  /// Причина: за одну сессию записи оператор закономерно нажимает «Отправить» несколько раз —
  /// после эскиза, после вытяжки и т.д. — и каждый такой клик обязан дать свой образ восприятия.
  /// Флаг «отправлено один раз на сессию» блокировал все последующие клики, поэтому вместо него
  /// хранится сигнатура последнего отправленного набора: идентичный набор пропускается
  /// (защита от двойного клика и от повторного пуша при остановке сессии), изменённый — проходит.
  /// <para>
  /// Класс намеренно не зависит от COM, WinForms и ISIDA: состояние гейта проверяемо
  /// регрессионным тестом (<c>CadOpsPushGuardTests</c>).
  /// </para>
  /// </remarks>
  internal sealed class CadOpsPushGuard
  {
    /// <summary>Сигнатура последнего отправленного набора; <c>null</c> — ничего не отправлялось.</summary>
    private string _lastSignature;

    /// <summary>
    /// Сигнатура последнего отправленного набора токенов; <c>null</c> — пушей ещё не было.
    /// </summary>
    internal string LastSignature
    {
      get { return _lastSignature; }
    }

    /// <summary>
    /// Признак того, что данный набор уже отправлялся последним пушем (клик дублируется).
    /// </summary>
    /// <param name="tokens">Токены набора операций в порядке воспроизведения.</param>
    /// <returns><c>true</c> — пуш нужно пропустить; <c>false</c> — набор новый, пуш разрешён.</returns>
    internal bool IsDuplicate(IEnumerable<string> tokens)
    {
      if (_lastSignature == null)
        return false;

      return SignatureOf(tokens) == _lastSignature;
    }

    /// <summary>
    /// Отмечает набор токенов как отправленный (вызывать после успешного пуша).
    /// </summary>
    /// <param name="tokens">Токены набора операций в порядке воспроизведения.</param>
    internal void MarkPushed(IEnumerable<string> tokens)
    {
      _lastSignature = SignatureOf(tokens);
    }

    /// <summary>
    /// Сбрасывает состояние гейта. Вызывается при старте новой сессии записи:
    /// набор операций в новой сессии не имеет отношения к предыдущей.
    /// </summary>
    internal void Reset()
    {
      _lastSignature = null;
    }

    /// <summary>
    /// Сигнатура набора токенов: порядок токенов значим (от него зависит ключ provenance),
    /// пустые элементы отбрасываются, разделитель — запятая.
    /// </summary>
    /// <param name="tokens">Токены набора операций; допустимо <c>null</c>.</param>
    /// <returns>Строка-сигнатура; для пустого входа — пустая строка.</returns>
    internal static string SignatureOf(IEnumerable<string> tokens)
    {
      var parts = new List<string>();
      if (tokens != null)
      {
        foreach (string token in tokens)
        {
          if (!string.IsNullOrWhiteSpace(token))
            parts.Add(token.Trim());
        }
      }

      return string.Join(",", parts.ToArray());
    }
  }
}