using System.Numerics;
namespace CageBeastMobile;
// Measured in Ogre bind space from R4 evaluated meshes. Stable cage keys are ordered by position, not object suffix.
internal static class DeckLayout {
 internal static readonly Vector3[] Pads=[
new(0.0000006f, 52.9480476f, 16.4500027f), // Rider pad - Driver
new(15.7870121f, 49.0501518f, 9.2829027f), // Rider pad - L front
new(15.6002245f, 48.0969200f, -6.5213127f), // Rider pad - L middle
new(11.1609538f, 47.2577820f, -18.2299032f), // Rider pad - L rear
new(-15.0611749f, 49.0612411f, 10.0059330f), // Rider pad - R front
new(-13.9500275f, 48.2482567f, -2.8497323f), // Rider pad - R middle
new(-11.6540017f, 47.3282089f, -16.8840981f), // Rider pad - R rear
 ];
 internal static readonly Vector3[] Cages=[
new(-19.5734177f, 30.6585153f, -14.0211894f), // cage-2
new(19.5734179f, 30.6585162f, -14.0211912f), // cage-3
new(-19.5734183f, 31.2085155f, -3.5455950f), // cage-0
new(19.5734190f, 31.2085136f, -3.5455944f), // cage-1
new(-19.5734197f, 31.2085155f, 6.9299964f), // cage-4
new(19.5734203f, 31.2085149f, 6.9300006f), // cage-5
 ];
}
