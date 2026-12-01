using FluentAssertions;
using Uzel.Domain;
using Uzel.Domain.Entities;
using Xunit;

namespace Uzel.Tests.Unit;

/// <summary>ТЗ §5: Daily каждый день; Monthly по DaysOfMonth; Rotating по RotationMap.</summary>
public class PprScheduleTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(27)]
    public void Monthly_AppliesOnlyOnConfiguredDays(int day)
    {
        var schedule = new PprSchedule { Frequency = Frequency.Monthly, DaysOfMonth = [2, 5, 6] };
        schedule.AppliesOn(new DateOnly(2026, 10, day)).Should().Be(day is 2 or 5 or 6);
    }

    [Fact]
    public void Daily_AppliesEveryDay()
    {
        var schedule = new PprSchedule { Frequency = Frequency.Daily };
        schedule.AppliesOn(new DateOnly(2026, 10, 26)).Should().BeTrue();
        schedule.AppliesOn(new DateOnly(2026, 11, 30)).Should().BeTrue();
    }

    [Fact]
    public void Rotating_ResolvesItemFromMap_PerDate()
    {
        var template = TestData.BuildOvkTemplate(out _, out _, out var rot1);
        var rotating = template.Schedules.Single(s => s.Frequency == Frequency.Rotating);

        template = RebaseRotation(template, rotating);

        var d2 = rotating.ResolveItems(template, new DateOnly(2026, 10, 2));
        var d5 = rotating.ResolveItems(template, new DateOnly(2026, 10, 5));
        var d6 = rotating.ResolveItems(template, new DateOnly(2026, 10, 6));

        d2.Should().ContainSingle().Which.Should().Be(rot1.Id);          // 02.10 — загрязнение частотных регуляторов+чистка
        d5.Should().ContainSingle().Which.Should().NotBe(rot1.Id); // 05.10 — дифф. датчики-реле давления
        d6.Should().BeEmpty();               // 06.10 — в карте нет дня → ничего не предписано
    }

    [Fact]
    public void Rotating_MapPointsToForeignItem_Throws()
    {
        var template = TestData.BuildOvkTemplate(out _, out _, out _);
        var rotating = template.Schedules.Single(s => s.Frequency == Frequency.Rotating);
        rotating.RotationMap.Clear();
        rotating.RotationMap[new DateOnly(2026, 10, 9)] = Guid.NewGuid();

        var act = () => rotating.ResolveItems(template, new DateOnly(2026, 10, 9));
        act.Should().Throw<DomainException>().Where(e => e.Code == "ppr.rotation_item_missing");
    }

    [Fact]
    public void PublishedTemplate_IsImmutable()
    {
        var template = TestData.BuildOvkTemplate(out _, out _, out _);
        var act = () => template.EnsureEditable();
        act.Should().Throw<DomainException>().Where(e => e.Code == "ppr.template_immutable");
    }

    [Fact]
    public void Publish_EmptyTemplate_Rejected()
    {
        var template = new PprTemplate { OrganizationId = TestData.Org };
        var act = () => template.Publish();
        act.Should().Throw<DomainException>().Where(e => e.Code == "ppr.template_empty");
    }

    [Fact]
    public void GroupPath_FullHierarchy_ForForm2()
    {
        var template = TestData.BuildOvkTemplate(out _, out _, out _);
        var aov = template.Groups.Single(g => g.Kind == GroupKind.Subblock);
        aov.Path(template.Groups).Should().Be("ОВ / АОВ");
    }

    private static PprTemplate RebaseRotation(PprTemplate template, PprSchedule rotating)
    {
        // Снимок: rotation-map ссылается на пункты конкретного шаблона; пересобираем карту на id из этого же вызова BuildOvkTemplate.
        var items = template.AllItems().ToList();
        var map = rotating.RotationMap.ToDictionary(kv => kv.Key, kv => kv.Value);
        rotating.RotationMap.Clear();
        foreach (var kv in map)
            if (items.Any(i => i.Id == kv.Value))
                rotating.RotationMap[kv.Key] = kv.Value;
        return template;
    }
}
