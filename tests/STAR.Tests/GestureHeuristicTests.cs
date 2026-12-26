using System.Collections.Generic;
using System.Linq;
using STAR_MUTIMEDIA.Models;
using STAR_MUTIMEDIA.Services;
using Xunit;

namespace STAR.Tests;

public class GestureHeuristicTests
{
    private static List<LandmarkPoint> BuildHand(bool thumbOut, bool indexUp, bool middleUp, bool ringUp, bool pinkyUp, double scaleX = 1.0, double scaleY = 1.0)
    {
        // Standard 21 MediaPipe landmarks (Y increases downward).
        var pts = Enumerable.Range(0, 21).Select(_ => new LandmarkPoint { X = 0.5, Y = 0.8 }).ToList();
        pts[0] = new LandmarkPoint { X = 0.50, Y = 0.90 }; // wrist
        pts[3] = new LandmarkPoint { X = 0.42, Y = 0.72 }; // thumb IP
        pts[4] = new LandmarkPoint { X = thumbOut ? 0.25 : 0.46, Y = 0.66 }; // thumb tip
        pts[17] = new LandmarkPoint { X = 0.62, Y = 0.68 }; // pinky MCP

        SetFinger(pts, 5, 6, 8, 0.42, indexUp);
        SetFinger(pts, 9, 10, 12, 0.49, middleUp);
        SetFinger(pts, 13, 14, 16, 0.56, ringUp);
        SetFinger(pts, 17, 18, 20, 0.62, pinkyUp);

        return pts.Select(p => new LandmarkPoint { X = p.X * scaleX, Y = p.Y * scaleY }).ToList();
    }

    private static void SetFinger(List<LandmarkPoint> pts, int mcp, int pip, int tip, double x, bool extended)
    {
        pts[mcp] = new LandmarkPoint { X = x, Y = 0.68 };
        pts[pip] = new LandmarkPoint { X = x, Y = 0.58 };
        pts[tip] = new LandmarkPoint { X = x, Y = extended ? 0.30 : 0.72 };
    }

    [Theory]
    [InlineData(1.0, 1.0)]
    [InlineData(1280.0, 720.0)]
    public void InferGesture_ClassifiesFist_RegardlessOfCoordinateScale(double sx, double sy)
    {
        var pts = BuildHand(thumbOut: false, indexUp: false, middleUp: false, ringUp: false, pinkyUp: false, sx, sy);
        var hand = new HandDetection
        {
            Landmarks = pts,
            BBox = new BoundingBox { X = pts.Min(p => p.X), Y = pts.Min(p => p.Y), Width = pts.Max(p => p.X) - pts.Min(p => p.X), Height = pts.Max(p => p.Y) - pts.Min(p => p.Y) }
        };

        var result = RealTimeDetectionService.InferGestureFromLandmarkHeuristics(hand);
        Assert.Equal("Fist", result.Type);
    }

    [Theory]
    [InlineData(1.0, 1.0)]
    [InlineData(1280.0, 720.0)]
    public void InferGesture_ClassifiesPointing_RegardlessOfCoordinateScale(double sx, double sy)
    {
        var pts = BuildHand(thumbOut: false, indexUp: true, middleUp: false, ringUp: false, pinkyUp: false, sx, sy);
        var hand = new HandDetection
        {
            Landmarks = pts,
            BBox = new BoundingBox { X = pts.Min(p => p.X), Y = pts.Min(p => p.Y), Width = pts.Max(p => p.X) - pts.Min(p => p.X), Height = pts.Max(p => p.Y) - pts.Min(p => p.Y) }
        };

        var result = RealTimeDetectionService.InferGestureFromLandmarkHeuristics(hand);
        Assert.Equal("Pointing", result.Type);
    }

    [Fact]
    public void InferGesture_ClassifiesOpenPalm_AndTwoFingers()
    {
        var palmPts = BuildHand(thumbOut: true, indexUp: true, middleUp: true, ringUp: true, pinkyUp: true, 640, 360);
        var twoPts = BuildHand(thumbOut: false, indexUp: true, middleUp: true, ringUp: false, pinkyUp: false, 640, 360);

        Assert.Equal("OpenPalm", RealTimeDetectionService.InferGestureFromLandmarkHeuristics(new HandDetection { Landmarks = palmPts }).Type);
        Assert.Equal("TwoFingers", RealTimeDetectionService.InferGestureFromLandmarkHeuristics(new HandDetection { Landmarks = twoPts }).Type);
    }
}
