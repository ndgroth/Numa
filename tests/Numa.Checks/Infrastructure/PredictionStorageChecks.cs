using Npgsql;
using Numa.Core;
using Numa.Intelligence;
using Numa.Learning;
using Numa.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Numa.Checks;

// Explicit test port only. Never resolve a reader or Studio connection.
internal static class PredictionStorageChecks
{
    private const PredictionTask TaskKind=PredictionTask.DraftDuration;
    private static byte[] Sample(int index)
    {
        var features=new float[PredictionSchema.Dimensions(TaskKind)];
        features[0]=index%2;
        features[1]=index%17/16f;
        return PredictionFiles.EncodeBatch(new([new(TaskKind,features,features[0],.5)]));
    }

    internal static async Task RunAsync(int port)
    {
        if (port is <1024 or >65535 or 5432)
            throw new ArgumentOutOfRangeException(nameof(port),"Choose a dedicated Numa test port.");
        var target=new NpgsqlConnectionStringBuilder
        {
            Host="127.0.0.1",Port=port,Database="numa_reader_test",Username="numa_reader_app",
            Timeout=5,CommandTimeout=15,SearchPath="pg_catalog"
        };
        await using var control=new NpgsqlConnection(target.ConnectionString);
        await control.OpenAsync();
        await using var check=new NpgsqlCommand("""
            SELECT current_database()='numa_reader_test' AND current_user='numa_reader_app'
                AND session_user=current_user AND inet_server_addr()='127.0.0.1'::inet AND inet_server_port()=$1
                AND to_regnamespace('numa_reader') IS NOT NULL
                AND to_regclass('numa_reader.prediction_state') IS NULL
                AND to_regclass('numa_reader.prediction_models') IS NULL
                AND to_regclass('numa_reader.prediction_batches') IS NULL
                AND to_regclass('numa_reader.reading_prediction_models') IS NULL
            """,control);
        check.Parameters.AddWithValue(port);
        Check.That(await check.ExecuteScalarAsync() is true,"Use a disposable Numa database without prediction tables.");
        await using var store=new PostgresReadingStore(target.ConnectionString);
        await using var peer=new PostgresReadingStore(target.ConnectionString);
        var initial=await Task.WhenAll(store.PredictionsAsync(default),peer.PredictionsAsync(default));
        Check.That(initial.All(s=>s==new StoredPredictions(null,null,null,0,0)),"Concurrent initialization failed.");
        await PersonalAsync(store,peer,control,target.ConnectionString);
        var first=await TrainAsync(store,peer,control);
        // Simulate the original three-table schema with a real release and
        // historical batches. Only relations created in this fixture are used.
        await using (var original=new NpgsqlCommand("""
            ALTER TABLE numa_reader.prediction_batches DROP COLUMN task;
            ALTER TABLE numa_reader.prediction_state DROP COLUMN validation
            """,control))
            await original.ExecuteNonQueryAsync();
        await using var restarted=new PostgresReadingStore(target.ConnectionString);
        var current=await restarted.PredictionsAsync(default);
        await using (var backfill=new NpgsqlCommand("""
            SELECT bool_and(task IS NOT DISTINCT FROM 'DraftDuration') FROM numa_reader.prediction_batches
            """,control))
            Check.That(await backfill.ExecuteScalarAsync() is true,"Earlier observations lost their task on migration.");
        Check.That(current.Package is {} payload && PredictionFiles.DecodePackage(payload).Id==first.Id &&
            current.Id==first.Id && current.Previous==null &&
            current.TrainedThrough==5*PredictionSchema.MinimumTest && current.Latest==current.TrainedThrough+1,
            "A trained version was lost on restart or consumed a later sample.");
        var host=new ReadingPredictions();
        host.Restore(current);
        var probe=PredictionFiles.DecodeBatch(Sample(1)).Rows[0].Features;
        Check.That(host.Current.Predict(TaskKind,probe)==first.Models.Single().Predict(probe),
            "The new host served a different score than the verified release.");
        Check.Throws<InvalidDataException>(()=>host.Restore(current with {Id=Guid.NewGuid(),Package=[1]}),
            "A corrupt release replaced the active model.");
        Check.That(host.Version==first.Id,"A failed refresh changed the active revision.");
        await VersionsAsync(store,restarted,first,current.Latest);
        await BackgroundAsync(store,restarted);
        await RetentionAsync(store,control);
        var after=await peer.PredictionsAsync(default);
        var lease=Guid.NewGuid();
        Check.That(after.Id!=null && await store.ClaimPredictionsAsync(lease,after.Latest,default) &&
            await store.FinishPredictionsAsync(lease,after.Latest,after.Id,null,null,default,
                rollback:true) && (await peer.PredictionsAsync(default)).Id==after.Previous,
            "A fenced automatic rollback did not restore the previous model.");
        // Only the four relations proven absent before this isolated rehearsal.
        await using var cleanup=new NpgsqlCommand("""
            DROP TABLE numa_reader.prediction_state, numa_reader.prediction_batches, numa_reader.prediction_models,
                numa_reader.reading_prediction_models
            """,control);
        await cleanup.ExecuteNonQueryAsync();
        Console.WriteLine("Passed PostgreSQL prediction training, restart, competing leases, stale updates, rollback and bounded history.");
    }

    private static async Task PersonalAsync(PostgresReadingStore store,PostgresReadingStore peer,
        NpgsqlConnection control,string connectionString)
    {
        var owner=Guid.NewGuid().ToString("N");
        var second=Guid.NewGuid().ToString("N");
        const int limit=IPersonalPredictionStore.MaxOtherReadings;
        var ids=Enumerable.Range(0,limit+4).Select(_=>Guid.NewGuid()).ToArray();
        var current=ids[0];
        var otherOwner=ids[^2];
        var inaccessible=ids[^1];
        await using (var seed=new NpgsqlCommand("""
            INSERT INTO numa_reader.readings(id,owner,revision,updated,book_id,title,scene_title,ended,save_json)
            SELECT id,CASE WHEN id=$2 THEN $3 ELSE $4 END,8,now()+n*interval '1 second',
                CASE WHEN id=$5 THEN $6 ELSE 'fixture-'||n END,'Fixture','Fixture',false,'{}'::jsonb
            FROM unnest($1::uuid[]) WITH ORDINALITY AS sample(id,n)
            """,control))
        {
            seed.Parameters.AddWithValue(ids);
            seed.Parameters.AddWithValue(otherOwner);
            seed.Parameters.AddWithValue(second);
            seed.Parameters.AddWithValue(owner);
            seed.Parameters.AddWithValue(inaccessible);
            seed.Parameters.AddWithValue($"upload-{Guid.NewGuid():N}");
            await seed.ExecuteNonQueryAsync();
        }
        try
        {
            var initial=await Task.WhenAll(store.PersonalPredictionsAsync(owner,current,default),
                peer.PersonalPredictionsAsync(owner,current,default));
            Check.That(initial.All(p=>p is {Revision:-1,Model:null,OtherReadings.Count:0}) &&
                await peer.PersonalPredictionsAsync(second,current,default)==null &&
                await peer.PersonalPredictionsAsync(owner,inaccessible,default)==null &&
                !await store.SavePersonalPredictionsAsync(owner,inaccessible,1,-1,[1],default) &&
                !await store.SavePersonalPredictionsAsync(second,current,1,-1,[1],default) &&
                !await store.SavePersonalPredictionsAsync(owner,current,9,-1,[1],default) &&
                !await store.SavePersonalPredictionsAsync(owner,current,1,0,[1],default) &&
                !await store.SavePersonalPredictionsAsync(owner,current,1,-1,
                    new byte[IPersonalPredictionStore.MaxModelBytes+1],default),
                "A private prediction bypassed access, size or committed revision checks.");
            var inserts=await Task.WhenAll(store.SavePersonalPredictionsAsync(owner,current,1,-1,[1],default),
                peer.SavePersonalPredictionsAsync(owner,current,1,-1,[2],default));
            var updates=await Task.WhenAll(store.SavePersonalPredictionsAsync(owner,current,2,1,[3],default),
                peer.SavePersonalPredictionsAsync(owner,current,2,1,[4],default));
            Check.That(inserts[0]!=inserts[1] && updates[0]!=updates[1] &&
                !await peer.SavePersonalPredictionsAsync(owner,current,2,2,[5],default) &&
                !await peer.SavePersonalPredictionsAsync(owner,current,3,1,[5],default) &&
                !await peer.SavePersonalPredictionsAsync(second,current,3,2,[5],default),
                "A replay, stale worker or different reader replaced an existing model.");
            for (int i=1;i<=limit+1;i++)
                Check.That(await store.SavePersonalPredictionsAsync(owner,ids[i],1,-1,[(byte)i],default),
                    "A separate reading could not save its model.");
            Check.That(await peer.SavePersonalPredictionsAsync(second,otherOwner,1,-1,[99],default),
                "The second owner could not save an independent model.");
            await using var fresh=new PostgresReadingStore(connectionString);
            var restored=await fresh.PersonalPredictionsAsync(owner,current,default);
            Check.That(restored is {Revision:2,Model:[var winner]} && winner==(updates[0]?3:4) &&
                restored.OtherReadings.Select(model=>(int)model.Single()).SequenceEqual(Enumerable.Range(2,limit).Reverse()),
                "A restart lost a model or mixed owners, duplicate evidence or stale readings into the reader model.");
            await using (var transfer=new NpgsqlCommand("UPDATE numa_reader.readings SET owner=$1 WHERE id=$2 AND owner=$3",control))
            {
                transfer.Parameters.AddWithValue(second);
                transfer.Parameters.AddWithValue(current);
                transfer.Parameters.AddWithValue(owner);
                Check.That(await transfer.ExecuteNonQueryAsync()==1,"Cannot transfer the test reading.");
            }
            Check.That(await store.PersonalPredictionsAsync(owner,current,default)==null &&
                await peer.PersonalPredictionsAsync(second,current,default) is {Revision:2,OtherReadings:[[99]]},
                "The personal model did not follow a transfer of reading ownership.");
            // Replace the opaque race-test payloads with the actual classifier.
            // A second host must rebuild its reader estimate from the private row.
            var state=new Reading {Id=current,Preference=ReaderPreference.Adaptive};
            var recorder=new ReadingPredictions(store);
            float[] option=[0,.5f,0,.5f,0,0,0,1,0,0];
            var turn=await recorder.BeginTurnAsync(new(second,current,2,"fixture",Guid.NewGuid()),state)
                ?? throw new InvalidOperationException("The private recorder did not open.");
            for (int i=0;i<ReaderPattern.MinimumDecisions;i++)
                turn.Engine.ObserveBatch([new(PredictionTask.Choice,option,1,.5),
                    new(PredictionTask.Choice,[1,.5f,0,.5f,0,0,0,0,0,1],0,.5)]);
            turn.Committed();
            await recorder.FlushPersonalAsync(default);
            var restarted=new ReadingPredictions(fresh);
            var same=(await restarted.ForReadingAsync(second,state)).Ask(PredictionTask.Choice,option,.5);
            var related=state with {Id=otherOwner};
            var elsewhere=(await restarted.ForReadingAsync(second,related)).Ask(PredictionTask.Choice,option,.5);
            Check.That(same.Learned && elsewhere.Learned && same.Score>elsewhere.Score && elsewhere.Score>.5,
                "The saved reading and reader classifiers did not influence predictions after restart.");
            await store.DeleteAsync(second,current);
            Check.That(!await peer.SavePersonalPredictionsAsync(second,current,4,3,[5],default) &&
                !(await restarted.ForReadingAsync(second,related)).Ask(PredictionTask.Choice,option,.5).Learned &&
                await fresh.PersonalPredictionsAsync(second,otherOwner,default) is {OtherReadings.Count:0},
                "A deleted reading still contributed to another reading.");
            await using var remains=new NpgsqlCommand(
                "SELECT EXISTS(SELECT 1 FROM numa_reader.reading_prediction_models WHERE reading_id=$1)",control);
            remains.Parameters.AddWithValue(current);
            Check.That(await remains.ExecuteScalarAsync() is false,"The reading's model did not cascade on deletion.");
        }
        finally
        {
            await using var remove=new NpgsqlCommand("DELETE FROM numa_reader.readings WHERE id=ANY($1)",control);
            remove.Parameters.AddWithValue(ids);
            await remove.ExecuteNonQueryAsync();
        }
        Console.WriteLine("Passed private model restart, owner isolation, bounded history, concurrent saves, transfer and deletion.");
    }

    private static async Task<PredictionPackage> TrainAsync(PostgresReadingStore store,PostgresReadingStore peer,
        NpgsqlConnection control)
    {
        const int count=5*PredictionSchema.MinimumTest;
        var data=Enumerable.Range(0,count).Select(Sample).ToArray();
        await Check.ThrowsAsync<ArgumentException>(()=>store.AppendPredictionsAsync(
            [data[0],new byte[IPredictionStore.MaxBatchBytes+1]],default),"A malformed batch was partly accepted.");
        foreach (var group in data.Chunk(IPredictionStore.MaxWriteBatches))
            await store.AppendPredictionsAsync(group,default);
        var stale=Guid.NewGuid();
        Check.That(!await store.ClaimPredictionsAsync(stale,count+1,default) &&
            await store.ClaimPredictionsAsync(stale,count,default),"A worker claimed a future training window.");
        await using (var expire=new NpgsqlCommand(
            "UPDATE numa_reader.prediction_state SET expires=clock_timestamp()-interval '1 second' WHERE lease=$1",control))
        {
            expire.Parameters.AddWithValue(stale);
            Check.That(await expire.ExecuteNonQueryAsync()==1,"Cannot expire the test lease.");
        }
        var a=Guid.NewGuid();
        var b=Guid.NewGuid();
        var claims=await Task.WhenAll(store.ClaimPredictionsAsync(a,count,default),peer.ClaimPredictionsAsync(b,count,default));
        Check.That(claims[0]!=claims[1],"Competing training claims shared a lease.");
        var winner=claims[0] ? a : b;
        await peer.AppendPredictionsAsync([Sample(count)],default);
        var input=(await store.PredictionWindowAsync(count,default)).Select(r=>r.Payload).ToList();
        Check.That(input.Count==count && input.Zip(data).All(pair=>pair.First.SequenceEqual(pair.Second)),
            "Training read a stale, uncommitted or reordered sample.");
        var learned=await PredictionTrainer.RefineAsync(input,null,_=>{},default)
            ?? throw new InvalidOperationException("The linear fixture failed its held-out benchmark.");
        var model=PredictionFiles.DecodePackage(learned);
        Check.That(model.ParentId==null && model.Models is [{Task:TaskKind}] &&
            !await store.FinishPredictionsAsync(stale,count,null,model.Id,learned,default) &&
            !await store.FinishPredictionsAsync(winner,count+1,null,model.Id,learned,default) &&
            !await store.FinishPredictionsAsync(winner,count,Guid.NewGuid(),model.Id,learned,default) &&
            !await store.FinishPredictionsAsync(winner,count,null,model.Id,new byte[IPredictionStore.MaxPackageBytes+1],default),
            "A stale, oversized or unmatched version was accepted.");
        var commits=await Task.WhenAll(store.FinishPredictionsAsync(winner,count,null,model.Id,learned,default),
            peer.FinishPredictionsAsync(winner,count,null,model.Id,learned,default));
        Check.That(commits[0]!=commits[1],"Two completions spent one training lease.");
        return model;
    }

    private static async Task VersionsAsync(PostgresReadingStore store,PostgresReadingStore peer,
        PredictionPackage first,long latest)
    {
        var lease=Guid.NewGuid();
        Check.That(await peer.ClaimPredictionsAsync(lease,latest,default) &&
            await store.FinishPredictionsAsync(lease,latest,first.Id,null,null,default) &&
            !await peer.ClaimPredictionsAsync(Guid.NewGuid(),latest,default) &&
            (await store.PredictionsAsync(default)).Id==first.Id,"A failed benchmark moved the active pointer.");
        await Task.WhenAll(store.AppendPredictionsAsync([Sample(1)],default),peer.AppendPredictionsAsync([Sample(2)],default));
        latest+=2;
        var second=first with {Id=Guid.NewGuid(),ParentId=first.Id};
        lease=Guid.NewGuid();
        Check.That(await store.ClaimPredictionsAsync(lease,latest,default) &&
            await store.FinishPredictionsAsync(lease,latest,first.Id,second.Id,PredictionFiles.EncodePackage(second),default) &&
            (await peer.PredictionsAsync(default)).Previous==first.Id,"Lost a concurrent append or the prior model.");
        await store.AppendPredictionsAsync([Sample(3)],default);
        lease=Guid.NewGuid();
        Check.That(await peer.ClaimPredictionsAsync(lease,latest+1,default) &&
            !await store.RollbackPredictionsAsync(first.Id,default) &&
            await store.RollbackPredictionsAsync(second.Id,default) &&
            (await peer.PredictionsAsync(default)).Id==first.Id &&
            !await peer.FinishPredictionsAsync(lease,latest+1,first.Id,null,null,default) &&
            await peer.RollbackPredictionsAsync(first.Id,default) &&
            (await store.PredictionsAsync(default))==new StoredPredictions(null,null,null,latest,latest+1),
            "Rollback retained a lease, lost the watermark or failed to restore the built-in rules.");
        lease=Guid.NewGuid();
        Check.That(await peer.ClaimPredictionsAsync(lease,latest+1,default) &&
            !await store.FinishPredictionsAsync(lease,latest+1,null,first.Id,PredictionFiles.EncodePackage(first),default) &&
            (await store.PredictionsAsync(default)).TrainedThrough==latest,
            "A duplicate version settled a lease without a successful publication.");
        Guid? parent=null;
        for (int i=0;i<PostgresReadingStore.PredictionVersions+1;i++)
        {
            if (i>0)
            {
                await peer.AppendPredictionsAsync([Sample(i)],default);
                lease=Guid.NewGuid();
                Check.That(await store.ClaimPredictionsAsync(lease,latest+1,default),"Missing a later lease.");
            }
            var next=first with {Id=Guid.NewGuid(),ParentId=parent};
            Check.That(await peer.FinishPredictionsAsync(lease,++latest,parent,next.Id,PredictionFiles.EncodePackage(next),default),
                "A valid version failed to publish after rollback.");
            parent=next.Id;
        }
    }

    private static async Task BackgroundAsync(PostgresReadingStore store,PostgresReadingStore peer)
    {
        var host=new ReadingPredictions();
        var credits=new AiCreditAccess(new ReadingGenerationChecks.Meter(),predictions:host);
        using var service=new PredictionRefinement(host,store,PredictionTrainer.RefineAsync,credits,TimeProvider.System,
            NullLogger<PredictionRefinement>.Instance);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var token=timeout.Token;
        var previous=await peer.PredictionsAsync(token);
        const PredictionTask task=PredictionTask.CharacterResponse;
        for (int i=0;i<100;i++)
            host.Current.Observe(task,[(i%2)*.8f+.1f,0,0,0,0,0],i%2,.5);
        await service.FlushAsync(token);
        await service.StartAsync(token);
        try
        {
            while (host.Overview?.Tasks.Any(t=>t.Task==task.ToString() && t.Status=="Shadow test")!=true)
                await Task.Delay(100,token);
            Check.That(credits.Executor.Predictions.Predict(task,[.9f,0,0,0,0,0])==null,
                "A shadow candidate influenced live decisions.");
            for (int i=0;i<20;i++)
                host.Current.Observe(task,[(i%2)*.8f+.1f,0,0,0,0,0],i%2,.5);
            await service.FlushAsync(token);
            await service.RefreshOnceAsync(token);
            var persisted=await peer.PredictionsAsync(token);
            var fresh=new ReadingPredictions();
            fresh.Restore(persisted);
            Check.That(persisted.Previous==previous.Id && persisted.Id==host.Version &&
                persisted.TrainedThrough==previous.Latest+120 &&
                fresh.Current.Predict(task,[.9f,0,0,0,0,0])>.5 &&
                fresh.Current.Predict(task,[.1f,0,0,0,0,0])<.5,
                "The background trainer did not activate and persist the held-out winner.");
        }
        finally { await service.StopAsync(default); }
    }

    private static async Task RetentionAsync(PostgresReadingStore store,NpgsqlConnection control)
    {
        var batches=Enumerable.Range(0,IPredictionStore.MaxBatches).Select(Sample).ToArray();
        foreach (var group in batches.Chunk(IPredictionStore.MaxWriteBatches))
            await store.AppendPredictionsAsync(group,default);
        var state=await store.PredictionsAsync(default);
        var retained=await store.PredictionWindowAsync(state.Latest,default);
        await using var count=new NpgsqlCommand("""
            SELECT (SELECT count(*) FROM numa_reader.prediction_models)=$1 AND
                   (SELECT count(*) FROM numa_reader.prediction_batches)=$2
            """,control);
        count.Parameters.AddWithValue(PostgresReadingStore.PredictionVersions);
        count.Parameters.AddWithValue(IPredictionStore.MaxBatches);
        Check.That(await count.ExecuteScalarAsync() is true && retained.Count==batches.Length &&
            retained.Take(120).All(r=>PredictionFiles.DecodeBatch(r.Payload).Rows[0].Task==PredictionTask.CharacterResponse) &&
            retained.Skip(120).Select(r=>r.Payload).Zip(batches.Skip(120)).All(pair=>pair.First.SequenceEqual(pair.Second)) &&
            state.Id is Guid id && state.Previous!=null && await store.RollbackPredictionsAsync(id,default) &&
            (await store.PredictionsAsync(default)).Id==state.Previous,"Rolling retention lost the wrong samples or parent.");
    }
}
