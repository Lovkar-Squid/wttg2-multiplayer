using WTTG2MP.Core.Session;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    public class AddressTests
    {
        [Theory]
        [InlineData("100.64.1.2:26950", "100.64.1.2", 26950)]
        [InlineData(" 100.64.1.2 : 1234 ", "100.64.1.2", 1234)]
        [InlineData("gaming-pc", "gaming-pc", 26950)]
        [InlineData("gaming-pc.tail1234.ts.net:27000", "gaming-pc.tail1234.ts.net", 27000)]
        public void Valid(string text, string host, int port)
        {
            string h;
            int p;
            Assert.True(Address.TrySplit(text, 26950, out h, out p));
            Assert.Equal(host, h);
            Assert.Equal(port, p);
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        [InlineData(":26950")]
        [InlineData("host:")]
        [InlineData("host:0")]
        [InlineData("host:70000")]
        [InlineData("host:abc")]
        [InlineData("a b")]
        [InlineData("::1")]
        public void Invalid(string text)
        {
            string h;
            int p;
            Assert.False(Address.TrySplit(text, 26950, out h, out p));
        }
    }
}
