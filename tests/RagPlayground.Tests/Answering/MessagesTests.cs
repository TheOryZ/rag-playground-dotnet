using RagPlayground.Core.Answering;

namespace RagPlayground.Tests.Answering;

public class MessagesTests
{
    [Fact]
    public void NotInDocuments_English_SaysNoInformationAboutThisQuestionWasFound()
        => Assert.Equal("I could not find any information about this question in the documents.", Messages.English.NotInDocuments);

    [Fact]
    public void NotInDocuments_Turkish_SaysNoInformationAboutThisQuestionWasFound()
        => Assert.Equal("Bu soruyla ilgili belgelerde bilgi bulamadım.", Messages.Turkish.NotInDocuments);

    [Fact]
    public void TheEnglishConstantUsedByTests_IsTheSameText()
        => Assert.Equal(Messages.English.NotInDocuments, RagAnswerer.NotInDocumentsMessage);
}
