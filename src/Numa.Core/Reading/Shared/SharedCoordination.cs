using System.Text.Json.Serialization;

namespace Numa.Core;

// Only this projection crosses the room boundary. A delegate receives a
// one-use reference, never the owner's private page or chosen alternative.
public sealed record DelegatedMove(int Seat,Guid GrantId);
public sealed record SharedMilestone(string Title,int Decisions);
public sealed record SharedRetrospective(int Sections,int Decisions,int JointDecisions,int? Minutes)
{
    public IReadOnlyList<SharedMilestone> Milestones { get; init; }=[];
}
public sealed record SharedCoordination(string? Objective,int? DelegateSeat,int? Choice,
    IReadOnlyList<DelegatedMove> Invitations,bool CanReadOn,bool Returning,bool Accepted,int Consents,int Readers,
    SharedRetrospective? Review);

internal sealed record SeatGrant(Guid Id,int Section,int Page,int Owner,int OwnerSeat,int Recipient,int RecipientSeat,int? Choice);
internal sealed record SeatObjective(int Reader,int Seat,string Text);
internal sealed record SharedPreferences(int Version,string Fingerprint,SeatGrant[] Grants,SeatObjective[] Objectives,
    int[] Consents,SharedPage[] Returning);

public sealed partial record SharedReading
{
    [JsonInclude,JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    internal SharedPreferences? Preferences { get; init; }
    [JsonIgnore] public bool CatchingUp=>Preferences?.Returning.Length>0;
    private SharedPage? ProgressFor(int seat)=>Preferences?.Returning.FirstOrDefault(p=>p.Seat==seat);
    public bool Returning(int seat)=>ProgressFor(seat)!=null;
    private static InvalidOperationException Unavailable()=>new("That permission or page is no longer available.");

    private bool GrantMatches(SeatGrant grant) =>
        grant.Id!=Guid.Empty && grant.Section==Section && grant.OwnerSeat!=grant.RecipientSeat &&
        (uint)grant.OwnerSeat<Positions.Length && (uint)grant.RecipientSeat<Positions.Length &&
        grant.Owner==ReaderAt(grant.OwnerSeat) && grant.Recipient==ReaderAt(grant.RecipientSeat) &&
        Positions[grant.OwnerSeat] is {Ready:false} place && place.Page==grant.Page;

    private static bool Independent(SharedSection section)=>section.Views.All(v=>v.Choices.Length==0) &&
        section.Rules is [{ Fallback:true,Add:not { Length:>0 },Remove:not { Length:>0 },Observations:not { Length:>0 } }];

    private void CheckPreferences(PairedStory story)
    {
        if (Preferences is not {} p) return;
        int size=Positions.Length;
        bool Valid(int index)=>(uint)index<size;
        bool ValidGrant(SeatGrant grant)
        {
            if (!GrantMatches(grant) || story.Sections[Section].Ending) return false;
            var view=story.Sections[Section].Views[grant.OwnerSeat];
            if ((uint)grant.Page>=view.Pages.Length) return false;
            return grant.Page==view.Pages.Length-1 && view.Choices.Length>0
                ? grant.Choice is int index && (uint)index<view.Choices.Length : grant.Choice==null;
        }
        if (p.Version!=1 || string.IsNullOrEmpty(p.Fingerprint) || p.Fingerprint!=story.Fingerprint ||
            (uint)Section>=story.Sections.Length || size!=story.Roles.Length ||
            Readers!=null && (Readers.Length!=size || Readers.Any(i=>!Valid(i)) || Readers.Distinct().Count()!=size) ||
            p.Grants==null || p.Objectives==null || p.Consents==null || p.Returning==null ||
            p.Grants.Length>size || p.Grants.Any(g=>g==null || !ValidGrant(g)) ||
            p.Grants.DistinctBy(g=>g.Owner).Count()!=p.Grants.Length ||
            p.Grants.DistinctBy(g=>g.Id).Count()!=p.Grants.Length ||
            p.Objectives.Length>size*size || p.Objectives.Any(o=>o==null || !Valid(o.Reader) || !Valid(o.Seat) ||
                o.Text is not {Length:>0 and <=200} || o.Text.Any(char.IsControl)) ||
            p.Objectives.DistinctBy(o=>(o.Reader,o.Seat)).Count()!=p.Objectives.Length ||
            p.Consents.Length>size || p.Consents.Any(i=>!Valid(i)) || p.Consents.Distinct().Count()!=p.Consents.Length ||
            p.Consents.Length>0 && !story.Sections[Section].Ending ||
            p.Returning.Length>=size || p.Returning.Any(r=>r==null || Synchronized || !Valid(r.Seat) ||
                Journal.LastOrDefault() is not {} last || last.Section!=r.Section || (uint)r.Section>=story.Sections.Length ||
                last.UnclaimedSeats?.Contains(r.Seat)==true || last.SeatFor(ReaderAt(r.Seat))!=r.Seat ||
                !Independent(story.Sections[r.Section]) || story.Sections[r.Section].Rules![0].To!=Section ||
                (uint)r.Page>=story.Sections[r.Section].Views[r.Seat].Pages.Length) ||
            p.Returning.DistinctBy(r=>r.Seat).Count()!=p.Returning.Length) throw Unavailable();
    }

    private SharedReading ClearGrants(SharedReading next,int seat,int? switched=null)
    {
        if (next.Preferences is not {Grants.Length:>0} p) return next;
        var keep=p.Grants.Where(g=>g.OwnerSeat!=seat && g.OwnerSeat!=switched &&
            (switched==null || g.RecipientSeat!=seat && g.RecipientSeat!=switched) && next.GrantMatches(g)).ToArray();
        return next with {Preferences=p with {Grants=keep}};
    }

    // At most one already-confirmed, non-branching section can separate
    // readers. Anyone still there keeps their own page and earlier journal.
    private bool MayReadOn(PairedStory story,int seat)
    {
        var section=story.Sections[Section];
        if (Synchronized || CatchingUp || Preferences?.Grants.Length>0 || !Independent(section) ||
            Positions[seat].Ready || Positions[seat].Page!=section.Views[seat].Pages.Length-1) return false;
        var next=story.Sections[section.Rules![0].To];
        return next.Views.All(v=>v.Choices.Length==0) || next.Views.All(v=>v.Choices.Length>0);
    }

    public SharedReading PageFor(PairedStory story,int seat)
    {
        RequireWorld(story);
        if (ProgressFor(seat) is not {} previous) return this;
        return this with
        {
            Section=previous.Section,Journal=Journal[..^1],Preferences=null,
            Positions=Enumerable.Repeat(new ReadingPosition(previous.Page),Positions.Length).ToArray(),
            Lines=Lines.Where(line=>line.Section<=previous.Section).ToArray()
        };
    }

    private SharedReading CatchUp(PairedStory story,int seat,SharedCommand command,SharedPage previous)
    {
        if (command.Section!=previous.Section || command.Page!=previous.Page) throw Unavailable();
        if (command.Move is SharedMove.Remember or SharedMove.Forget)
        {
            var marked=PageFor(story,seat).UpdateMark(story,seat,command);
            return this with {Marks=marked.Marks,MarkVersions=marked.MarkVersions};
        }
        if (command.Move!=SharedMove.Next || Preferences is not {} p) throw Unavailable();
        var others=p.Returning.Where(r=>r.Seat!=seat).ToList();
        if (previous.Page+1<story.Sections[previous.Section].Views[seat].Pages.Length)
            others.Add(previous with {Page=previous.Page+1});
        return UpdatePositions(Positions,seat) with {Preferences=p with {Returning=[..others]}};
    }

    public SharedCoordination CoordinationFor(PairedStory story,int seat,IReadOnlyCollection<int> open)
    {
        RequireWorld(story);
        if ((uint)seat>=Positions.Length || open.Contains(seat) || InvalidOpenSeats(open)) throw Unavailable();
        int reader=ReaderAt(seat);
        var mine=Preferences?.Objectives.FirstOrDefault(o=>o.Reader==reader && o.Seat==seat);
        var granted=Preferences?.Grants.FirstOrDefault(g=>g.Owner==reader && !open.Contains(g.RecipientSeat));
        var offers=Preferences?.Grants.Where(g=>g.Recipient==reader && !open.Contains(g.OwnerSeat))
            .Select(g=>new DelegatedMove(g.OwnerSeat,g.Id)).ToArray() ?? [];
        var occupied=Enumerable.Range(0,Positions.Length).Except(open).Select(ReaderAt).ToArray();
        var consent=Preferences?.Consents.Intersect(occupied).ToArray() ?? [];
        SharedRetrospective? review=null;
        if (story.Sections[Section].Ending && !CatchingUp && occupied.Length>1 && occupied.Length==consent.Length)
        {
            // Count only sections attended by everyone in this final group.
            // The common retrospective has no prose, role labels or vote values.
            var shared=Journal.Where(j=>occupied.All(r=>j.UnclaimedSeats?.Contains(j.SeatFor(r))!=true)).ToArray();
            var counts=shared.Select(j=>occupied.Count(r=>j.ChoiceFor(j.SeatFor(r))!=null)).ToArray();
            review=new(shared.Length,counts.Sum(),counts.Count(n=>n>1),story.Version==3 ?
                shared.Sum(j=>story.Sections[j.Section].DurationMinutes) : null)
            {
                Milestones=shared.Select((entry,i)=>new SharedMilestone(story.Sections[entry.Section].Title,counts[i]))
                    .Where(m=>m.Decisions>0).TakeLast(12).ToArray()
            };
        }
        return new(story.Sections[Section].Ending && !Returning(seat) ? null : mine?.Text,
            granted?.RecipientSeat,granted?.Choice,offers,MayReadOn(story,seat),Returning(seat),
            consent.Contains(reader),consent.Length,occupied.Length,review);
    }

    private SharedReading Coordinate(PairedStory story,int seat,SharedCommand command,IReadOnlyCollection<int> open,
        IReadOnlyCollection<int>? absent)
    {
        if (command.ExpectedSeat!=seat || command.ExpectedSeatVersion!=SeatVersion(seat) ||
            command.Page!=Positions[seat].Page || string.IsNullOrEmpty(story.Fingerprint)) throw Unavailable();
        var data=Preferences ?? new SharedPreferences(1,story.Fingerprint,[],[],[],[]);
        var section=story.Sections[Section];
        var reader=ReaderAt(seat);
        SharedReading Save(SharedPreferences updated)=>UpdatePositions(Positions,seat) with {Preferences=updated};
        if (command.Move is SharedMove.JoinReview or SharedMove.LeaveReview)
        {
            if (!section.Ending || CatchingUp || Positions.Length-open.Count<2) throw Unavailable();
            var consent=data.Consents.Where(i=>i!=reader).ToList();
            if (command.Move==SharedMove.JoinReview) consent.Add(reader);
            return Save(data with {Consents=[..consent]});
        }
        if (command.Move==SharedMove.SetObjective)
        {
            var text=command.Text?.Trim() ?? "";
            if (text.Length>200 || text.Any(char.IsControl) || section.Ending && text.Length!=0) throw Unavailable();
            var goals=data.Objectives.Where(o=>o.Reader!=reader || o.Seat!=seat).ToList();
            if (text.Length>0) goals.Add(new(reader,seat,text));
            return Save(data with {Objectives=[..goals]});
        }
        if (section.Ending || CatchingUp) throw Unavailable();
        if (command.Move==SharedMove.ReadOn)
        {
            if (!MayReadOn(story,seat)) throw Unavailable();
            var delayed=Enumerable.Range(0,Positions.Length).Where(i=>i!=seat && !open.Contains(i) && !Positions[i].Ready)
                .Select(i=>new SharedPage(i,Section,Positions[i].Page)).ToArray();
            var all=Positions.Select((p,i)=>open.Contains(i) || i==seat ? p :
                new ReadingPosition(section.Views[i].Pages.Length-1,true)).ToArray();
            var ready=this with {Positions=all};
            var next=ready.MoveCurrent(story,seat,command with {Move=SharedMove.Next},open);
            return next with {Preferences=data with {Returning=delayed}};
        }
        if (command.Move==SharedMove.RevokeMove)
            return Save(data with {Grants=data.Grants.Where(g=>g.Owner!=reader).ToArray()});
        if (command.OtherSeat is not int other || (uint)other>=Positions.Length || other==seat || open.Contains(other) ||
            command.GrantId is not Guid id || id==Guid.Empty) throw Unavailable();
        if (command.Move==SharedMove.GrantMove)
        {
            var view=section.Views[seat];
            bool last=command.Page==view.Pages.Length-1;
            bool decides=last && view.Choices.Length>0;
            if (Positions[seat].Ready || command.OtherVersion!=SeatVersion(other) || data.Grants.Any(g=>g.Id==id) ||
                last && !decides && section.HasReaderDecision(open) ||
                (decides ? command.Choice is not int choice || (uint)choice>=view.Choices.Length :
                    command.Choice!=null)) throw Unavailable();
            var grant=new SeatGrant(id,Section,command.Page,reader,seat,ReaderAt(other),other,command.Choice);
            return Save(data with {Grants=[..data.Grants.Where(g=>g.Owner!=reader),grant]});
        }
        if (command.Move!=SharedMove.UseGrant || absent?.Contains(other)!=true || command.Choice!=null ||
            command.OtherVersion!=SeatVersion(other) ||
            data.Grants.FirstOrDefault(g=>g.Id==id && g.OwnerSeat==other && g.Recipient==reader) is not {} permission ||
            !GrantMatches(permission)) throw Unavailable();
        // A delegate cannot choose a different action, communicate in the
        // owner's name, switch roles or change a private objective.
        var fixedMove=new SharedCommand(permission.Choice==null ? SharedMove.Next : SharedMove.Choose,
            Section,permission.Page,permission.Choice);
        return ClearGrants(MoveCurrent(story,other,fixedMove,open),other);
    }
}
