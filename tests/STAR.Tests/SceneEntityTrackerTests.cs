using System.Collections.Generic;
using STAR_MUTIMEDIA.Models;
using STAR_MUTIMEDIA.Services;
using Xunit;

namespace STAR.Tests;

public class SceneEntityTrackerTests
{
    [Fact]
    public void Assign_MaintainsTrackId_ForOverlappingSameLabelEntity()
    {
        var tracker = new SceneEntityTracker();
        var frame1 = new List<SceneEntity>
        {
            new() { Label = "person", Category = "Human", BBox = new BoundingBox { X = 100, Y = 100, Width = 80, Height = 160 } }
        };
        tracker.Assign(frame1);
        var initialId = frame1[0].TrackId;
        Assert.True(initialId > 0);

        var frame2 = new List<SceneEntity>
        {
            new() { Label = "person", Category = "Human", BBox = new BoundingBox { X = 108, Y = 104, Width = 80, Height = 160 } }
        };
        tracker.Assign(frame2);
        Assert.Equal(initialId, frame2[0].TrackId);
    }

    [Fact]
    public void Assign_DoesNotReuseTrackId_WhenLabelChanges()
    {
        var tracker = new SceneEntityTracker();
        var frame1 = new List<SceneEntity>
        {
            new() { Label = "cat", Category = "Animal", BBox = new BoundingBox { X = 20, Y = 20, Width = 60, Height = 60 } }
        };
        tracker.Assign(frame1);

        var frame2 = new List<SceneEntity>
        {
            new() { Label = "dog", Category = "Animal", BBox = new BoundingBox { X = 20, Y = 20, Width = 60, Height = 60 } }
        };
        tracker.Assign(frame2);

        Assert.NotEqual(frame1[0].TrackId, frame2[0].TrackId);
    }

    [Fact]
    public void Assign_ExpiresTrack_AfterMaxMissedFrames()
    {
        var tracker = new SceneEntityTracker();
        var first = new List<SceneEntity>
        {
            new() { Label = "car", Category = "Object", BBox = new BoundingBox { X = 10, Y = 10, Width = 100, Height = 50 } }
        };
        tracker.Assign(first);
        var oldId = first[0].TrackId;

        for (var i = 0; i < 9; i++)
        {
            tracker.Assign(new List<SceneEntity>());
        }

        var reappeared = new List<SceneEntity>
        {
            new() { Label = "car", Category = "Object", BBox = new BoundingBox { X = 10, Y = 10, Width = 100, Height = 50 } }
        };
        tracker.Assign(reappeared);

        Assert.NotEqual(oldId, reappeared[0].TrackId);
    }
}
