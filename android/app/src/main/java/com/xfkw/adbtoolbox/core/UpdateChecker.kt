package com.xfkw.adbtoolbox.core

import com.xfkw.adbtoolbox.BuildConfig
import com.xfkw.adbtoolbox.model.UpdateCheckResult
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL

object UpdateChecker {
    const val REPO_OWNER = "xfkw"
    const val REPO_URL = "https://github.com/xfkw/AdbToolbox"
    private const val API_URL = "https://api.github.com/repos/xfkw/AdbToolbox/releases/latest"
    private const val WEB_LATEST_URL = "$REPO_URL/releases/latest"

    suspend fun checkForUpdate(): UpdateCheckResult = withContext(Dispatchers.IO) {
        val current = "v${BuildConfig.VERSION_NAME}"
        try {
            val conn = (URL(API_URL).openConnection() as HttpURLConnection).apply {
                connectTimeout = 8000
                readTimeout = 8000
                setRequestProperty("User-Agent", "AdbToolbox-Android/1.0")
                setRequestProperty("Accept", "application/vnd.github+json")
            }
            val code = conn.responseCode
            if (code == 200) {
                val json = conn.inputStream.bufferedReader().readText()
                val obj = JSONObject(json)
                val tag = obj.optString("tag_name", current)
                val notes = obj.optString("body", "")
                val htmlUrl = obj.optString("html_url", REPO_URL)
                return@withContext UpdateCheckResult(
                    hasUpdate = isNewer(tag, BuildConfig.VERSION_NAME),
                    currentVersion = current,
                    latestVersion = tag,
                    releaseNotes = notes,
                    releaseUrl = htmlUrl
                )
            }
            if (code == 403 || code == 429) {
                return@withContext checkViaRedirect(current)
            }
            UpdateCheckResult(false, current, current, error = "检查失败 (HTTP $code)")
        } catch (e: Exception) {
            // Fallback to redirect before failing
            val fb = checkViaRedirect(current)
            if (fb.error == null) fb else UpdateCheckResult(false, current, current, error = "网络异常：${e.message}")
        }
    }

    private fun checkViaRedirect(current: String): UpdateCheckResult {
        return try {
            val conn = (URL(WEB_LATEST_URL).openConnection() as HttpURLConnection).apply {
                instanceFollowRedirects = false
                connectTimeout = 8000
                readTimeout = 8000
                setRequestProperty("User-Agent", "AdbToolbox-Android/1.0")
            }
            val loc = conn.getHeaderField("Location") ?: ""
            val marker = "/releases/tag/"
            val idx = loc.indexOf(marker)
            if (idx < 0) return UpdateCheckResult(false, current, current, error = "未能解析版本信息")
            val tag = loc.substring(idx + marker.length).trim().trimEnd('/')
            UpdateCheckResult(
                hasUpdate = isNewer(tag, BuildConfig.VERSION_NAME),
                currentVersion = current,
                latestVersion = tag,
                releaseNotes = "检测到新版本，点击前往 GitHub 下载更新。",
                releaseUrl = if (loc.startsWith("http")) loc else "https://github.com$loc"
            )
        } catch (e: Exception) {
            UpdateCheckResult(false, current, current, error = e.message)
        }
    }

    private fun isNewer(tag: String, current: String): Boolean {
        val a = tag.trimStart('v', 'V').substringBefore('-').split('.').map { it.toIntOrNull() ?: 0 }
        val b = current.trimStart('v', 'V').substringBefore('-').split('.').map { it.toIntOrNull() ?: 0 }
        for (i in 0 until maxOf(a.size, b.size)) {
            val av = a.getOrElse(i) { 0 }
            val bv = b.getOrElse(i) { 0 }
            if (av != bv) return av > bv
        }
        return false
    }
}
