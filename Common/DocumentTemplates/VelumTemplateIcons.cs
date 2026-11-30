using System.Drawing;
using System.IO;
using System.Reflection;

namespace Velum.UI.DocumentTemplates
{
  /// <summary>
  /// Загрузка PNG-иконок формы шаблонов из папки <c>icons</c> рядом со сборкой.
  /// </summary>
  /// <remarks>
  /// Формы Velum не встраивают иконки в ресурсы: <c>*.png</c> копируются в выходную папку
  /// при сборке. Отсутствующий или повреждённый файл — не ошибка, форма работает с текстом.
  /// </remarks>
  internal static class VelumTemplateIcons
  {
    /// <summary>
    /// Загружает иконку по имени файла (<c>Add.png</c>), ищет в <c>icons</c> и рядом со сборкой.
    /// </summary>
    /// <param name="fileName">Имя файла иконки.</param>
    /// <returns>Копия изображения или <c>null</c>, если файл не найден/не читается.</returns>
    internal static Image TryLoad(string fileName)
    {
      if (string.IsNullOrWhiteSpace(fileName))
        return null;

      try
      {
        string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        if (string.IsNullOrEmpty(dir))
          return null;

        string[] candidates =
        {
          Path.Combine(dir, "icons", fileName),
          Path.Combine(dir, fileName)
        };

        foreach (string path in candidates)
        {
          if (!File.Exists(path))
            continue;

          // Копия обязательна: ImageList/ContextMenuStrip владеют исходным Bitmap,
          // а Bitmap(path) держит файл открытым.
          using (var loaded = new Bitmap(path))
            return new Bitmap(loaded);
        }
      }
      catch
      {
      }

      return null;
    }
  }
}
