package app.vexadeck.android

import android.app.Application

/**
 * The app has no global state beyond the ViewModel: no analytics, no crash
 * reporting, no background workers. This class exists as the process anchor
 * declared in the manifest.
 */
class VexaApplication : Application()
