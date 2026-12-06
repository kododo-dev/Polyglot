import { useState, type ReactNode } from 'react'
import { Alert, Box, Button, IconButton, Stack, Tooltip, Typography } from '@mui/material'
import ContentCopyIcon from '@mui/icons-material/ContentCopy'
import CheckIcon from '@mui/icons-material/Check'
import { LoadingRows, Section, codeSx, pageSx, useI18n } from '@kododo-dev/way-shell'
import { errorMessages } from './hooks.ts'

/** The page under the PageHeader. */
export function PageBody({ children }: { children: ReactNode }) {
  return <Box sx={pageSx}><Stack spacing={2}>{children}</Stack></Box>
}

/** The data of a page, its outline until it is there, or what went wrong. */
export function Loaded<T>({ data, error, retry, children }: { data: T | undefined; error: unknown; retry(): unknown; children(data: T): ReactNode }) {
  const { t } = useI18n()
  if (data !== undefined) return <>{children(data)}</>
  if (error === undefined) return <Section flush><LoadingRows /></Section>
  return (
    <Alert severity="error" role="alert" action={<Button color="inherit" onClick={() => void retry()}>{t('tryAgain')}</Button>}>
      {t('loadError')}
      {errorMessages(error, t).map((m) => <div key={m}>{m}</div>)}
    </Alert>
  )
}

export function Messages({ severity, messages, onClose }: {
  severity: 'success' | 'error' | 'warning' | 'info'
  messages: string[]
  onClose?(): void
}) {
  if (messages.length === 0) return null
  return (
    <Alert severity={severity} onClose={onClose} role={severity === 'error' ? 'alert' : 'status'}>
      {messages.map((m) => <div key={m}>{m}</div>)}
    </Alert>
  )
}

/** The name of a block within a section. */
export function Label({ children }: { children: ReactNode }) {
  return <Typography color="textSecondary" sx={{ fontSize: '0.8125rem', fontWeight: 500, mb: 0.75 }}>{children}</Typography>
}

/** Text to copy, such as a token, with a copy button. */
export function CopyField({ value, label, testId }: { value: string; label: string; testId?: string }) {
  const { t } = useI18n()
  const [copied, setCopied] = useState(false)
  const copy = async () => {
    try {
      await navigator.clipboard.writeText(value)
      setCopied(true)
      setTimeout(() => setCopied(false), 2000)
    } catch {
      // clipboard blocked; the text stays selectable
    }
  }
  return (
    <Box sx={{ display: 'flex', alignItems: 'center', gap: 1, px: 1.5, py: 1, borderRadius: '8px', bgcolor: 'action.hover' }}>
      <Typography component="code" data-testid={testId} sx={{ flex: 1, minWidth: 0, overflowWrap: 'anywhere', ...codeSx }}>
        {value}
      </Typography>
      <Tooltip title={copied ? t('copied') : t('copy')}>
        <IconButton onClick={copy} aria-label={`${t('copy')}: ${label}`}>
          {copied ? <CheckIcon fontSize="small" /> : <ContentCopyIcon fontSize="small" />}
        </IconButton>
      </Tooltip>
    </Box>
  )
}

/** A command to run, such as a curl call. */
export function CodeBlock({ children }: { children: string }) {
  return (
    <Box
      component="pre"
      sx={{ m: 0, p: 1.5, borderRadius: '8px', bgcolor: 'action.hover', whiteSpace: 'pre-wrap', overflowWrap: 'anywhere', ...codeSx }}
    >
      {children}
    </Box>
  )
}

const UNITS: [Intl.RelativeTimeFormatUnit, number][] = [
  ['year', 31536000], ['month', 2592000], ['week', 604800], ['day', 86400], ['hour', 3600], ['minute', 60],
]

/** A point in time as "3 days ago", the exact time on hover; `empty` when there is none. */
export function Time({ value, empty = '' }: { value: string | null | undefined; empty?: string }) {
  const { t, language } = useI18n()
  // Relative to when the row was rendered first, so a re-render does not change the text under the pointer.
  const [now] = useState(Date.now)
  if (!value) return <span>{empty}</span>
  const at = new Date(value)
  const seconds = (at.getTime() - now) / 1000
  const [unit, size] = UNITS.find(([, s]) => Math.abs(seconds) >= s) ?? ['second', 1]
  const text = Math.abs(seconds) < 60 ? t('justNow') : new Intl.RelativeTimeFormat(language, { numeric: 'auto' }).format(Math.round(seconds / size), unit)
  return (
    <Tooltip title={at.toLocaleString(language)}>
      <time dateTime={value}>{text}</time>
    </Tooltip>
  )
}
