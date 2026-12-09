using AwesomeAssertions;

namespace Facturas.Net.Cli.Tests;

public class TaxIdRulesTests
{
    // CUIT públicos, verificados contra la constancia de inscripción de ARCA.
    private static readonly string[] _real = ["33693450239", "30703088534", "30500010912", "20123456786"];

    [Fact]
    public void Accepts_cuit_that_arca_issued()
    {
        foreach (var taxId in _real)
        {
            TaxIdRules.IsValid(taxId).Should().BeTrue();
        }
    }

    [Theory]
    [InlineData("33-69345023-9")]
    [InlineData("30 70308853 4")]
    [InlineData("  20123456786  ")]
    public void Accepts_the_same_numbers_with_hyphens_or_spaces(string raw) => TaxIdRules.IsValid(raw).Should().BeTrue();

    [Fact]
    public void Rejects_every_other_check_digit_for_a_valid_cuit()
    {
        foreach (var taxId in _real)
        {
            for (var digit = 0; digit < 10; digit++)
            {
                var candidate = taxId[..10] + digit;
                if (candidate != taxId)
                {
                    TaxIdRules.IsValid(candidate).Should().BeFalse(candidate);
                }
            }
        }
    }

    [Fact]
    public void Rejects_a_remainder_of_one()
    {
        for (var digit = 0; digit < 10; digit++)
        {
            TaxIdRules.IsValid($"2000000001{digit}").Should().BeFalse();
        }
    }

    [Fact]
    public void Says_nothing_about_a_valid_one() => TaxIdRules.DescribeProblem("20123456786").Should().BeNull();

    [Theory]
    [InlineData("2012345678", "CUIT inválido: 2012345678 tiene 10 dígitos y necesita 11.")]
    [InlineData("201234567860", "CUIT inválido: 201234567860 tiene 12 dígitos y necesita 11.")]
    [InlineData("2", "CUIT inválido: 2 tiene 1 dígito y necesita 11.")]
    [InlineData("20-1234567-8", "CUIT inválido: 2012345678 tiene 10 dígitos y necesita 11.")]
    [InlineData("20123456789", "CUIT inválido: 20123456789 no pasa el dígito verificador.")]
    [InlineData("33-69345023-1", "CUIT inválido: 33693450231 no pasa el dígito verificador.")]
    [InlineData("20abc456786", "CUIT inválido: 20abc456786 tiene caracteres que no son dígitos.")]
    [InlineData(" CUIT 20123456786 ", "CUIT inválido: CUIT 20123456786 tiene caracteres que no son dígitos.")]
    public void Describes_the_problem(string raw, string expected) => TaxIdRules.DescribeProblem(raw).Should().Be(expected);

    [Theory]
    [InlineData("20-12345678-6")]
    [InlineData(" 20 12345678 6 ")]
    [InlineData("20.12345678.6")]
    public void Normalize_keeps_only_what_arca_stores(string raw) => TaxIdRules.Normalize(raw).Should().Be("20123456786");
}
