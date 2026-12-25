using Sandbox;

internal static class StAsset
{
	internal static bool Exists( string path ) => !string.IsNullOrWhiteSpace( path ) &&
		(FileSystem.Mounted.FileExists( path + "_c" ) || FileSystem.Mounted.FileExists( path ));

	internal static string Audio( string configured, string legacy, string fallback )
	{
		if ( Exists( configured ) ) return configured;
		return Exists( legacy ) ? legacy : fallback;
	}
}
