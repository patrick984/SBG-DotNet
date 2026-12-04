namespace SbgECom.BinaryMessages;

/// <summary>Three signed 32-bit values in wire order.</summary>
public readonly record struct Int32Vector3(int X, int Y, int Z);

/// <summary>Three signed 16-bit values in wire order.</summary>
public readonly record struct Int16Vector3(short X, short Y, short Z);

/// <summary>Latitude and longitude in degrees (positive north and east), altitude above mean sea level in meters.</summary>
public readonly record struct GeoPosition(double Latitude, double Longitude, double Altitude);
