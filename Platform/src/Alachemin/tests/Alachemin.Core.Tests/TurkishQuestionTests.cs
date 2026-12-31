using Alachemin.Core.Translation;
using Xunit;

namespace Alachemin.Core.Tests;

public class TurkishQuestionTests
{
    [Theory]
    [InlineData("Daha istersen mi?", "Daha ister misin?")]
    [InlineData("Bunu yaparsan mı?", "Bunu yapar mısın?")]
    [InlineData("Onu görürsen mi?", "Onu görür müsün?")]
    [InlineData("Bu doğru değilmi?", "Bu doğru değil mi?")]
    [InlineData("Burada su varmı?", "Burada su var mı?")]
    [InlineData("Eğer istersen gel.", "Eğer istersen gel.")]
    [InlineData("Hey, daha istersen? Hala biraz var.", "Hey, daha ister misin? Hala biraz var.")]
    [InlineData("Kimi gördün?", "Kimi gördün?")]
    public void Fixes_question_forms(string input, string expected) => Assert.Equal(expected, TurkishPostEdit.FixQuestionForms(input));
}
