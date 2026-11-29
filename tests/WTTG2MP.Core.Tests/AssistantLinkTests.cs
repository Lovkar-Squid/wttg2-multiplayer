using WTTG2MP.Core.Ui;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    /// <summary>The link to the WTTG2 Assistant fan tool (0.13.1).</summary>
    public class AssistantLinkTests
    {
        [Fact]
        public void The_default_is_the_assistants_page()
        {
            Assert.Equal("https://fiercethundr.github.io/wttg2-assistant/", AssistantLink.DefaultUrl);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("not a url")]
        [InlineData("file:///C:/Windows/System32/calc.exe")]
        [InlineData("ftp://example.com/")]
        [InlineData("javascript:alert(1)")]
        public void An_empty_or_unsafe_entry_falls_back_to_the_default(string configured)
        {
            Assert.Equal(AssistantLink.DefaultUrl, AssistantLink.Resolve(configured));
        }

        [Theory]
        [InlineData("https://example.com/assistant/")]
        [InlineData("http://localhost:8080/")]
        public void An_http_address_is_used_as_configured(string configured)
        {
            Assert.Equal(configured, AssistantLink.Resolve(configured));
            Assert.Equal(configured, AssistantLink.Resolve("  " + configured + " "));
        }
    }
}
