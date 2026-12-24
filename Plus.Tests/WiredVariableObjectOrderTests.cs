using Plus.HabboHotel.Items.Wired.Variables;
using Xunit;

namespace Plus.Tests;

public sealed class WiredVariableObjectOrderTests
{
    [Theory]
    [InlineData("-230 -231 -200 -232 -233 -234 -266 -205 -206 -270 -240 -241 -210 -211 -247 -250 -220 -221 -223 user:12 user:7")]
    [InlineData("-230 -231 -200 -232 -233 -234 -266 -205 -206 -272 -241 -210 -211 -247")]
    [InlineData("~420 -230 -231 -232 -233 -234 ~430 ~431 -247 -200 -266 -205 -206 -271 ~400 ~401 -210 ~402 -211 ~403 -280 ~410 ~411 ~412 ~413")]
    [InlineData("-129 -130 -100 -101 -102 -140 -141 -110 -180 -2100 -2101 -2102 -2103 -120 -2104 -121 -2105 -122 -2106 -123 -2107 -125 -126")]
    public void AnObjectListsItsVariablesInHabbosOrder(string expected)
    {
        var ids = expected.Split(' ');
        var custom = ids.Where(id => id.Contains(':'));
        var shuffled = ids.Where(id => !id.Contains(':')).OrderBy(id => id, StringComparer.Ordinal).Concat(custom).Select((id, index) => (id, (long)index));

        Assert.Equal(ids, WiredVariableMenu.InObjectOrder([.. shuffled]).Select(row => row.Id));
    }
}
