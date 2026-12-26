using AwesomeAssertions;
using PulsaTranscript;
using Xunit;

namespace Pulsa.Tests.Transcript;

/// <summary>
/// The gate a proposed correction must pass: every changed stretch has to sound like what it replaces.
/// Cases are from a real run on a Korean meeting transcript — the accepted ones were right, the rejected
/// ones were plausible-looking inventions pulled in by the glossary.
/// </summary>
public class CorrectionGateTests
{
    private static readonly CorrectionGate Gate = new();

    [Theory]
    [InlineData("참석제는 저 김인수 팀장", "참석자는 저 김민수 팀장")]      // one consonant off
    [InlineData("이사 연 드리", "이서연 대리")]                            // re-spaced, vowels off
    [InlineData("지금부터 마케팅 팀 주간 회를 시작하겠습니다", "지금부터 마케팅 팀 주간 회의를 시작하겠습니다")]
    [InlineData("할인보다 사은 품 선호가", "할인보다 사은품 선호가")]        // spacing only
    [InlineData("같은 장수에서 진행하겠습니다.", "같은 장소에서 진행하겠습니다.")]
    [InlineData("the meeting on tusday", "the meeting on Tuesday")]
    public void Accepts_a_correction_that_sounds_like_the_original(string original, string refined)
    {
        Gate.Accepts(original, refined).Should().BeTrue();
    }

    [Theory]
    [InlineData("1주 금요일까지 이 센 승인을 받아 오겠습니다", "1주 금요일까지 배너 시안 승인을 받아 오겠습니다")]
    [InlineData("'유가 끝난 다음 줄아서 고객 반응이 가장 좋을 것 같습니다.'", "'가을 프로모션이 끝난 다음에 할인이 고객 반응이 가장 좋을 것 같습니다.'")]
    [InlineData("1주 금요일까지 승인을 받아 오겠습니다", "1주 후 금요일까지 승인을 받아 오겠습니다")] // inserted a word
    [InlineData("the budget is ten", "the budget is ten million won")]
    public void Rejects_a_correction_that_brings_in_words_the_original_does_not_sound_like(string original, string refined)
    {
        Gate.Accepts(original, refined).Should().BeFalse();
    }

    [Theory]
    [InlineData("예산은 1,200만 원입니다", "예산은 1,300만 원입니다")]
    [InlineData("3월 18일로 정하겠습니다", "3월 28일로 정하겠습니다")]
    [InlineData("창고에 120개가 남아 있습니다", "창고에 20개가 남아 있습니다")]
    [InlineData("a rate of 3.5 percent", "a rate of 35 percent")]
    [InlineData("we ship 412 units", "we ship 421 units")]
    public void Rejects_a_correction_that_changes_a_number(string original, string refined)
    {
        Gate.Accepts(original, refined).Should().BeFalse();
    }

    [Theory]
    [InlineData("311일에 350개가 들어옵니다", "3월 11일에 350개가 들어옵니다")]   // the same digits, spelled as a date
    [InlineData("출시 1은 3월 18일입니다", "출시일은 3월 18일입니다")]            // a syllable written as the digit it sounds like
    [InlineData("배송비는 3000원으로", "배송비는 3,000원으로")]
    public void Accepts_a_correction_that_keeps_the_numbers(string original, string refined)
    {
        Gate.Accepts(original, refined).Should().BeTrue();
    }

    [Theory]
    [InlineData("재고가 있습니다", "재고가 없습니다")]
    [InlineData("그렇게 진행하지 않습니다", "그렇게 진행하지 있습니다")]
    [InlineData("we can ship it", "we can't ship it")]
    [InlineData("this is now approved", "this is not approved")]
    public void Rejects_a_correction_that_turns_yes_into_no(string original, string refined)
    {
        Gate.Accepts(original, refined).Should().BeFalse();
        Gate.Accepts(refined, original).Should().BeFalse();
    }

    [Fact]
    public void An_unchanged_cue_passes()
    {
        Gate.Accepts("박준호 사원입니다", "박준호 사원입니다").Should().BeTrue();
    }
}
