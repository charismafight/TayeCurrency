/**
 * UTC 时间转本地时间显示
 */
export const formatLocalTime = (utcDate: string): string => {
  if (!utcDate) return ''
  try {
    const date = new Date(utcDate)
    return date.toLocaleString('zh-CN', {
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
      hour: '2-digit',
      minute: '2-digit',
      second: '2-digit'
    })
  } catch {
    return utcDate
  }
}

/**
 * UTC 时间转本地日期
 */
export const formatLocalDate = (utcDate: string): string => {
  if (!utcDate) return ''
  try {
    const date = new Date(utcDate)
    return date.toLocaleDateString('zh-CN', {
      year: 'numeric',
      month: '2-digit',
      day: '2-digit'
    })
  } catch {
    return utcDate
  }
}
