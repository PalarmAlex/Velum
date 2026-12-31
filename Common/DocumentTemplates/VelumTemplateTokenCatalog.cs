using System;

namespace Velum.UI.DocumentTemplates
{
  /// <summary>
  /// Сессионный кэш репозитория токенов справочника кодов параметров шаблона:
  /// загрузка выполняется при первом обращении, результат кэшируется до конца сессии
  /// (file-watcher нет — замена файла на диске подхватится после перезапуска SolidWorks).
  /// </summary>
  /// <remarks>
  /// Класс тонкий: вся логика индексов и разбора — в <see cref="VelumTemplateTokenRepository"/>.
  /// Разделение нужно, чтобы форма имён и будущий парсер имени получали один и тот же
  /// экземпляр справочника без дублирования загрузки.
  /// </remarks>
  internal static class VelumTemplateTokenCatalog
  {
    /// <summary>Кэшированный репозиторий (создаётся при первом обращении).</summary>
    private static VelumTemplateTokenRepository _repository;

    /// <summary>
    /// Возвращает репозиторий справочника токенов; при первом обращении выполняет загрузку.
    /// </summary>
    /// <returns>Репозиторий с загруженным (или пустым при сбое) справочником.</returns>
    internal static VelumTemplateTokenRepository GetRepository()
    {
      if (_repository == null)
      {
        _repository = new VelumTemplateTokenRepository();
        _repository.Load();
      }

      return _repository;
    }

    /// <summary>
    /// Сбрасывает кэш: следующий вызов <see cref="GetRepository"/> перечитает справочник
    /// с диска. Используется в тестах и при смене каталога шаблонов.
    /// </summary>
    internal static void Reset()
    {
      _repository = null;
    }
  }
}