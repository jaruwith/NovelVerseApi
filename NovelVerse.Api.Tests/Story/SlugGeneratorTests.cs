using NovelVerse.Application.Features.Story.Services;
namespace NovelVerse.Api.Tests.Story;
public sealed class SlugGeneratorTests
{
 [Theory]
 [InlineData("Hello,  Story!!","hello-story")]
 [InlineData("  นิยาย รัก  ","นิยาย-รัก")]
 [InlineData("A---B___C","a-b-c")]
 public void Generate_ProducesSafeKebabCase(string input,string expected)=>Assert.Equal(expected,SlugGenerator.Generate(input));
 [Fact] public void Generate_CanProduceEmpty_ForUnsupportedPunctuation()=>Assert.Empty(SlugGenerator.Generate("!!!"));
 [Fact] public void GeneratedThaiSlug_IsValid()
 {var slug=SlugGenerator.Generate("\u0E19\u0E34\u0E22\u0E32\u0E22\u0E23\u0E31\u0E01 \u0E17\u0E14\u0E2A\u0E2D\u0E1A");Assert.True(SlugGenerator.IsValid(slug));}
}
