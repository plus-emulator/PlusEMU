using Xunit;

namespace Plus.Tests;

// The stored form of the saves of Give Variable, Change Variable Value, Variable Value Match and Variable Age Match.
public sealed class WiredVariableBoxSaveTests
{
    private const string Give = "wf_act_give_var", Change = "wf_act_change_var_val", Match = "wf_cnd_var_val_match", Age = "wf_cnd_var_age_match";

    [Theory]
    [InlineData(Give, new int[0], new[] { 1, 0, 0, 0, 0, -10, 0 })]
    [InlineData(Give, new[] { 7, 9, 5, 3, 4, 33, 4 }, new[] { 0, 9, 5, 1, 1, 0, 1 })]
    [InlineData(Give, new[] { -1, -1, -1, -1, -1, -1, -1 }, new[] { 0, -1, -1, 1, 0, 0, 1 })]
    [InlineData(Change, new[] { 1 }, new[] { 1, 0, 0, 0, 0, -10, 0 })]
    [InlineData(Change, new[] { 7, 9, 5, 3, 4, 33, 4 }, new[] { 0, 0, 1, 3, 4, 0, 1 })]
    [InlineData(Change, new[] { 1, 60, 0, 0, 0, -20, 0, 5 }, new[] { 1, 60, 0, 0, 0, -20, 0 })]
    [InlineData(Match, new[] { 1, 3 }, new[] { 1, 3, 0, 0, 0, -10, 0 })]
    [InlineData(Match, new[] { -1, -1, -1, 0, 0, -1, -1 }, new[] { 0, 0, 0, 0, 0, 0, 1 })]
    [InlineData(Match, new[] { -10, 6, 1, 0, 0, -10, 0 }, new[] { -10, 0, 1, 0, 0, -10, 0 })]
    [InlineData(Age, new int[0], new[] { 1, 0, 0, 0, 0, 1, 0, -10 })]
    [InlineData(Age, new[] { 7, 1, 9, 0, 5, 12, 4, 33 }, new[] { 0, 1, 1, 0, 5, 1, 1, 0 })]
    [InlineData(Age, new[] { 1, 2, 1, 1, 0, 7, 0, 1 }, new[] { 1, 2, 1, 1, 0, 7, 0, 1 })]
    [InlineData(Age, new[] { 1, 2, 1, 0, -5, 7, 1, 1 }, new[] { 1, 2, 1, 0, -5, 7, 1, 1 })]
    [InlineData(Age, new[] { 1, 5, 1, 0, 5, 7, 1, -20 }, new[] { 1, 5, 1, 0, 5, 7, 1, -20 })]
    public void AnOddSaveIsRepaired(string name, int[] sent, int[] stored)
    {
        using var save = new WiredRawSave(name);
        var result = save.Save(ints: sent, text: "text", variables: ["user:5"]);

        Assert.True(result.Accepted, result.ToString());
        Assert.Equal(stored, result.Ints);
        Assert.Equal("", result.Text);
        Assert.Equal(["user:5", "0"], result.Variables);
    }

    [Theory]
    [InlineData(Match)]
    [InlineData(Age)]
    public void AVariableOfAnotherHolderTypeIsKeptAndATextIsNot(string name)
    {
        using var save = new WiredRawSave(name);

        Assert.Equal(["furni:5", "ctx:6"], save.Save(variables: ["furni:5", "ctx:6"]).Variables);
        Assert.Equal(["0", "0"], save.Save(variables: ["abc", "x y"]).Variables);
    }

    [Theory]
    [InlineData(Give, 3)]
    [InlineData(Change, 3)]
    [InlineData("wf_act_remove_var", 2)]
    [InlineData(Match, 3)]
    [InlineData(Age, 3)]
    public void AnExtraVariableIsRefusedWithTheCountKey(string name, int count)
    {
        using var save = new WiredRawSave(name);

        Assert.Equal("wiredfurni.error.invalid_variable_count", save.Save(variables: [.. Enumerable.Repeat("user:5", count)]).Key);
    }
}
