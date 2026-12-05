using Ayikla.Core.Analysis;
using Ayikla.Core.Review;

namespace Ayikla.Core.Tests.Review;

/// <summary>Önemli kişi eşleme (Aşama 15): görünüm imzaları arasındaki uzaklık; eşleşme "olası"dır.</summary>
public class PeopleTests
{
    [Fact]
    public void Ambiguous_look_does_not_choose_a_person_by_list_order()
    {
        ImportantPerson[] people = [new("A", Bride), new("B", Bride with { })];
        Assert.Null(People.Match(BrideElsewhere, people));
        Assert.Null(People.Match(BrideElsewhere, people.Reverse().ToArray()));
    }

    public static readonly FaceAppearance Bride = new([0.9f, 0.1f, 0f, 0f], [0f, 0.1f, 0.9f, 0f], [0.60f, 0.42f]);
    public static readonly FaceAppearance BrideElsewhere = new([0.85f, 0.15f, 0f, 0f], [0f, 0.15f, 0.85f, 0f], [0.61f, 0.42f]);
    public static readonly FaceAppearance Groom = new([0f, 0f, 0.1f, 0.9f], [0f, 0f, 0.95f, 0.05f], [0.58f, 0.43f]);

    [Fact]
    public void Same_person_is_close_and_different_clothing_is_far()
    {
        Assert.True(People.Distance(Bride, BrideElsewhere) < People.MatchDistance, $"{People.Distance(Bride, BrideElsewhere):F2}");
        Assert.True(People.Distance(Bride, Groom) > People.MatchDistance, $"{People.Distance(Bride, Groom):F2}");
    }

    [Fact]
    public void Missing_clothing_falls_back_to_hair_and_skin()
    {
        // Yakın plan: kıyafet kadrajda yok.
        var closeUp = BrideElsewhere with { Clothing = [] };

        Assert.True(People.Distance(Bride, closeUp) < People.MatchDistance);
    }

    [Fact]
    public void Match_picks_the_nearest_person()
    {
        ImportantPerson[] people = [new("Gelin", Bride), new("Damat", Groom)];

        Assert.Equal("Gelin", People.Match(BrideElsewhere, people)?.Name);
        Assert.Null(People.Match(null, people));
        Assert.Null(People.Match(new FaceAppearance([0f, 0.5f, 0.5f, 0f], [], []), people));
    }

    [Fact]
    public void Match_follows_a_changed_people_list()
    {
        // Aşama 18: son eşleme yüz başına saklanır (hız); yeni kişi listesinde eski sonuç dönmemeli.
        var face = BrideElsewhere with { };

        Assert.Equal("Gelin", People.Match(face, [new("Gelin", Bride)])?.Name);
        Assert.Null(People.Match(face, [new("Damat", Groom)]));
        Assert.Equal("Gelin 2", People.Match(face, [new("Damat", Groom), new("Gelin 2", Bride)])?.Name);
    }

    [Fact]
    public void Faces_cluster_by_appearance()
    {
        var clusters = People.Cluster([Bride, Groom, BrideElsewhere]);

        Assert.Equal(2, clusters.Count);
        Assert.Equal([0, 2], clusters[0]);
        Assert.Equal([1], clusters[1]);
    }
}
