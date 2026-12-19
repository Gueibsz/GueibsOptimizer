using System.Reflection;
using System.Reflection.Emit;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-059: o teste do relatório do Meu PC conferia que o texto não tinha Environment.UserName. Num PC cujo usuário se
/// chama "Gueibs", ele falhava por causa do nome do próprio app ("Gueibs Optimizer") no título, sem vazamento nenhum: o
/// teste dependia do PC (regra do BUG-020) e não provava nada, porque o relatório só monta o texto dos dados recebidos.
/// Agora a garantia é conferida no código compilado: nenhum método do relatório chama quem lê o nome da pessoa ou do PC.
/// </summary>
public sealed class Bug059_RelatorioSemIdentidadeNaoDependeDoPc
{
    [Theory]
    [InlineData(typeof(MyPcReport))]
    [InlineData(typeof(PcDetailsLogic))]
    public void RelatorioNuncaLeONomeDaPessoaNemDoPc(Type type)
    {
        var leaks = AllMethods(type)
            .SelectMany(m => CalledMethods(m).Where(IsIdentityRead).Select(c => $"{m.DeclaringType?.Name}.{m.Name} → {c.DeclaringType?.Name}.{c.Name}"))
            .ToList();
        Assert.Empty(leaks);
    }

    /// <summary>Prova de que a varredura enxerga a chamada: este método lê o nome do PC de propósito.</summary>
    [Fact]
    public void VarreduraAchaLeituraDeIdentidade()
    {
        var method = typeof(Bug059_RelatorioSemIdentidadeNaoDependeDoPc).GetMethod(nameof(LeONomeDoPc), BindingFlags.NonPublic | BindingFlags.Static)!;
        Assert.Contains(CalledMethods(method), IsIdentityRead);
        Assert.Contains(AllMethods(typeof(Amostra)).SelectMany(CalledMethods), IsIdentityRead);
    }

    private static string LeONomeDoPc() => Environment.MachineName;

    private static class Amostra
    {
        // Lambda: o compilador a põe numa classe aninhada, que a varredura também precisa olhar.
        public static Func<string> Usuario => () => Environment.UserName;
    }

    private static bool IsIdentityRead(MethodBase m) =>
        (m.DeclaringType == typeof(Environment) && m.Name is "get_UserName" or "get_MachineName" or "get_UserDomainName") ||
        (m.DeclaringType == typeof(System.Net.Dns) && m.Name == "GetHostName");

    private static IEnumerable<MethodBase> AllMethods(Type type)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (var m in type.GetMethods(all)) yield return m;
        foreach (var c in type.GetConstructors(all)) yield return c;
        foreach (var nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            foreach (var m in AllMethods(nested)) yield return m;
    }

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(o => o.Value);

    /// <summary>Métodos chamados no IL (call, callvirt, newobj, ldftn), lendo as instruções uma a uma.</summary>
    private static List<MethodBase> CalledMethods(MethodBase method)
    {
        var found = new List<MethodBase>();
        byte[]? il = method.GetMethodBody()?.GetILAsByteArray();
        if (il is null) return found;

        int i = 0;
        while (i < il.Length)
        {
            short value = il[i] == 0xFE ? unchecked((short)(0xFE00 | il[i + 1])) : il[i];
            i += il[i] == 0xFE ? 2 : 1;
            var op = OpCodesByValue[value];
            if (op.OperandType == OperandType.InlineMethod)
            {
                int token = BitConverter.ToInt32(il, i);
                try
                {
                    var target = method.Module.ResolveMethod(token,
                        method.DeclaringType is { IsGenericType: true } t ? t.GetGenericArguments() : null,
                        method.IsGenericMethod ? method.GetGenericArguments() : null);
                    if (target is not null) found.Add(target);
                }
                catch (ArgumentException) { }
            }
            i += op.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i),
                _ => 4
            };
        }
        return found;
    }
}
