import { useCallback, useState, type FormEvent } from 'react'
import { Alert, Box, Button, Stack, TextField, Typography } from '@mui/material'
import { PageHeader, Section, StatusTag, useI18n, useShell } from '@kododo-dev/way-shell'
import type { Account } from '../api.ts'
import { Loaded, Messages, PageBody } from '../shared.tsx'
import { errorMessages, useLoad } from '../hooks.ts'

function PasswordForm({ minLength }: { minLength: number }) {
  const { api } = useShell()
  const { t } = useI18n()
  const [current, setCurrent] = useState('')
  const [next, setNext] = useState('')
  const [message, setMessage] = useState<string[]>([])
  const [errors, setErrors] = useState<string[]>([])
  const [busy, setBusy] = useState(false)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setMessage([])
    setErrors([])
    setBusy(true)
    try {
      await api.post('ChangePassword', { currentPassword: current, newPassword: next })
      setCurrent('')
      setNext('')
      setMessage([t('passwordChanged')])
    } catch (err) {
      setErrors(errorMessages(err, t))
    } finally {
      setBusy(false)
    }
  }

  return (
    <Section title={t('changePassword')}>
      <Stack component="form" spacing={2} onSubmit={submit} sx={{ maxWidth: 380 }}>
        <Messages severity="success" messages={message} />
        <Messages severity="error" messages={errors} />
        <TextField size="small" label={t('currentPassword')} type="password" required autoComplete="current-password" value={current}
          onChange={(e) => setCurrent(e.target.value)} />
        <TextField size="small" label={t('newPassword')} type="password" required autoComplete="new-password" value={next}
          helperText={t('passwordHint', { count: minLength })} slotProps={{ htmlInput: { minLength } }} onChange={(e) => setNext(e.target.value)} />
        <Box><Button type="submit" variant="contained" disabled={busy}>{t('changePassword')}</Button></Box>
      </Stack>
    </Section>
  )
}

export default function AccountPage() {
  const { api } = useShell()
  const { t } = useI18n()
  const { data, error, reload } = useLoad(useCallback(() => api.post<Account>('Account'), [api]))

  return (
    <>
      <PageHeader title={t('account')} />
      <PageBody>
        <Loaded data={data} error={error} retry={reload}>
          {(a) => (
            <>
              {a.role === 'None' && <Alert severity="info">{t('noAccessYet')} {t('noAccessYetDetail')}</Alert>}
              <Section title={a.displayName.trim() || a.username} actions={<StatusTag>{a.role === 'None' ? t('noAccess') : t(`role${a.role}`)}</StatusTag>}>
                <Typography color="text.secondary" sx={{ fontSize: '0.875rem' }}>
                  {t('signedInAs')} {a.username}{a.hasPassword ? '' : ` ${t('throughSso')}`}
                </Typography>
              </Section>
              {a.isDemo ? <Alert severity="info">{t('passwordDemo')}</Alert> : a.hasPassword && <PasswordForm minLength={a.minPasswordLength} />}
            </>
          )}
        </Loaded>
      </PageBody>
    </>
  )
}
