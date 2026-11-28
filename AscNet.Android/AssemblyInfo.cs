using Android.App;

// The server listens on 2335/8080 and stays in a foreground service, so these are always needed.
[assembly: UsesPermission("android.permission.INTERNET")]
[assembly: UsesPermission("android.permission.ACCESS_NETWORK_STATE")]
[assembly: UsesPermission("android.permission.FOREGROUND_SERVICE")]
[assembly: UsesPermission("android.permission.FOREGROUND_SERVICE_DATA_SYNC")]
[assembly: UsesPermission("android.permission.POST_NOTIFICATIONS")]

// The save lives in the public Downloads folder (下载/acsNet存档) so a file manager or adb pull can take it.
// Public directories need "all files access" on Android 11+; 10 and below use the legacy runtime permission.
[assembly: UsesPermission("android.permission.MANAGE_EXTERNAL_STORAGE")]
[assembly: UsesPermission("android.permission.WRITE_EXTERNAL_STORAGE", MaxSdkVersion = 29)]
[assembly: UsesPermission("android.permission.READ_EXTERNAL_STORAGE", MaxSdkVersion = 32)]
