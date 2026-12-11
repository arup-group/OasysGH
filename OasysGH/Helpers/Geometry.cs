using System;
using System.Collections.Generic;
using System.Linq;
using Grasshopper.Kernel.Geometry.Delaunay;
using Oasys.Taxonomy.Geometry;
using Oasys.Taxonomy.Profiles;
using OasysGH.Units;
using OasysUnits;
using OasysUnits.Units;
using Rhino.Geometry;

namespace OasysGH.Helpers {

  public readonly struct BrepPolylineResult {
    public Polyline Boundary { get; }
    public List<Polyline> Voids { get; }
    public Plane Plane { get; }
    public bool IsApproximated { get; }

    public BrepPolylineResult(Polyline boundary, List<Polyline> voids, Plane plane, bool isApproximated = false) {
      Boundary = boundary;
      Voids = voids;
      Plane = plane;
      IsApproximated = isApproximated;
    }
  }

  public static class Geometry {
    public static List<IPoint2d> PointsFromRhinoPolyline(Polyline polyline, LengthUnit lengthUnit, Plane local) {
      if (polyline.First() != polyline.Last()) {
        polyline.Add(polyline.First());
      }

      var points = new List<IPoint2d>();

      // map points to XY plane so we can create local points from x and y coordinates
      var xform = Transform.PlaneToPlane(local, Plane.WorldXY);

      for (int i = 0; i < polyline.Count - 1; i++)
      // -1 on count because the profile is always closed and thus doesn´t
      // need the last point being equal to first as a rhino polyline needs
      {
        Point3d point3d = polyline[i];
        point3d.Transform(xform);
        IPoint2d point2d = new Oasys.Taxonomy.Geometry.Point2d(
          new Length(point3d.X, lengthUnit),
          new Length(point3d.Y, lengthUnit));
        points.Add(point2d);
      }

      return points;
    }

    public static IPolygon PolygonFromRhinoPolyline(Polyline polyline, LengthUnit lengthUnit, Plane local) {
      var polygon = new Polygon() {
        Points = PointsFromRhinoPolyline(polyline, lengthUnit, local)
      };
      return polygon;
    }

    public static BrepPolylineResult PolyLineFromBrep(Brep brep) {

      BrepFace mainFace = brep.Faces.OrderByDescending(face => {
        BoundingBox bbox = face.GetBoundingBox(true);
        return bbox.Area;
      }).FirstOrDefault();

      if (!mainFace.OuterLoop.To3dCurve().TryGetPolyline(out Polyline polyline)) {
        throw new Exception("Cannot extract polyline from Brep surface.");
      }

      List<Polyline> voids = ExtractInnerVoids(mainFace);

      Plane plane = PlaneFromFace(mainFace);

      return new BrepPolylineResult(polyline, voids, plane);
    }

    public static BrepPolylineResult PolyLineFromBrep(Brep brep, Rhino.RhinoDoc document) {
      if (brep == null) {
        throw new ArgumentNullException(nameof(brep));
      }

      BrepFace mainFace = brep.Faces.OrderByDescending(face => face.GetBoundingBox(true).Area).FirstOrDefault();
      if (mainFace == null) {
        throw new ArgumentException("The profile Brep must have a planar face.", nameof(brep));
      }
      bool isPlanar = document == null
        ? mainFace.TryGetPlane(out Plane plane)
        : mainFace.TryGetPlane(out plane, document.ModelAbsoluteTolerance);
      if (!isPlanar) {
        throw new ArgumentException("The profile Brep must have a planar face.", nameof(brep));
      }

      bool approximated = false;
      Polyline boundary = PolylineFromCurve(mainFace.OuterLoop.To3dCurve(), document, ref approximated);
      var voids = new List<Polyline>();
      foreach (BrepLoop loop in mainFace.Loops) {
        if (loop.LoopType == BrepLoopType.Inner) {
          voids.Add(PolylineFromCurve(loop.To3dCurve(), document, ref approximated));
        }
      }
      return new BrepPolylineResult(boundary, voids, ProfilePlane(boundary, OrientPlane(plane)), approximated);
    }

    public static Polyline PolylineFromCurve(Curve curve, Rhino.RhinoDoc document, ref bool approximated) {
      if (curve.TryGetPolyline(out Polyline polyline)) {
        return polyline;
      }
      if (document == null || document.ModelAbsoluteTolerance <= 0 || document.ModelAngleToleranceRadians <= 0) {
        throw new ArgumentException("A Rhino document with valid model tolerances is required to approximate a curved profile.");
      }
      var approximation = curve.ToPolyline(document.ModelAbsoluteTolerance, document.ModelAngleToleranceRadians, 0, 0);
      if (approximation == null || !approximation.TryGetPolyline(out polyline) || !polyline.IsClosed || !polyline.IsValid) {
        throw new ArgumentException("Cannot approximate the profile boundary as a closed polyline.");
      }
      approximated = true;
      return polyline;
    }

    public static Plane ProfilePlane(Polyline boundary, Plane plane) {
      return boundary.All(point => Math.Abs(point.X) <= Rhino.RhinoMath.ZeroTolerance) ? Plane.WorldYZ : plane;
    }

    private static Plane PlaneFromFace(BrepFace mainFace) {
      mainFace.TryGetPlane(out Plane plane);
      return OrientPlane(plane);
    }

    private static Plane OrientPlane(Plane plane) {
      // planer normal should point upwards
      // for consistent profile creation
      if (plane.Normal.Z < 0) {
        plane = new Plane(plane.Origin, -plane.Normal);
      }
      return plane;
    }

    private static List<Polyline> ExtractInnerVoids(BrepFace mainFace) {
      var voids = new List<Polyline>();
      foreach (BrepLoop loop in mainFace.Loops) {
        if (loop.LoopType == BrepLoopType.Inner) {
          Curve voidCurve = loop.To3dCurve();
          if (voidCurve.TryGetPolyline(out Polyline voidPolyline)) {
            voids.Add(voidPolyline);
          }
          else {
            throw new Exception("Cannot extract polyline from Brep inner loop.");
          }
        }
      }
      return voids;
    }
  }
}
