import { useCallback, useState, type FormEvent } from 'react'
import {
  Alert, Box, Button, Dialog, DialogActions, DialogContent, DialogTitle, Link, Stack, TextField, ToggleButton, ToggleButtonGroup,
  Typography,
} from '@mui/material'
import AddIcon from '@mui/icons-material/Add'
import {
  EmptyState, ListHead, PageHeader, Section, StatusTag, codeSx, columnsSx, listSx, useI18n, useShell, wideList,
} from '@kododo-dev/way-shell'
import type { ApiKey, ApiKeys, CreatedKey } from '../api.ts'
import { DemoKeyPanel } from '../DemoKeyPanel.tsx'
import { CodeBlock, CopyField, Loaded, Messages, PageBody, Label, Time } from '../shared.tsx'
import { cellNames } from '../cells.ts'
import { errorMessages, useLoad } from '../hooks.ts'
import { useConfirm } from '../confirm.tsx'

/** The UTC day `days` from today, as a date input wants it. */
function inDays(days: number) {
  const day = new Date()
  day.setUTCDate(day.getUTCDate() + days)
  return day.toISOString().slice(0, 10)
}

function NewKeyDialog({ open, maxLength, onClose, onCreated }: {
  open: boolean
  maxLength: number
  onClose(): void
  onCreated(key: CreatedKey): Promise<void>
}) {
  const { api } = useShell()
  const { t } = useI18n()
  const [name, setName] = useState('')
  const [preset, setPreset] = useState<string>('')
  const [validThrough, setValidThrough] = useState('')
  const [errors, setErrors] = useState<string[]>([])
  const [busy, setBusy] = useState(false)

  const close = () => {
    setName('')
    setPreset('')
    setValidThrough('')
    setErrors([])
    onClose()
  }
  // The presets fill the date; picking a date by hand clears them.
  const choosePreset = (value: string | null) => {
    if (value === null) return
    setPreset(value)
    setValidThrough(value ? inDays(Number(value)) : '')
  }
  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true)
    try {
      const key = await api.post<CreatedKey>('CreateKey', { name, validThrough: validThrough || null })
      close()
      await onCreated(key)
    } catch (err) {
      setErrors(errorMessages(err, t))
    } finally {
      setBusy(false)
    }
  }

  return (
    <Dialog open={open} onClose={close} maxWidth="xs" fullWidth slotProps={{ paper: { component: 'form', onSubmit: submit } }}>
      <DialogTitle sx={{ fontSize: '1.125rem', fontWeight: 600 }}>{t('newKey')}</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          <Messages severity="error" messages={errors} />
          <TextField size="small" label={t('name')} required autoFocus autoComplete="off" value={name}
            helperText={t('keyNameHint')} slotProps={{ htmlInput: { maxLength } }} onChange={(e) => setName(e.target.value)} />
          <div>
            <Label>{t('expires')}</Label>
            <ToggleButtonGroup size="small" exclusive value={preset} onChange={(_, v: string | null) => choosePreset(v)} aria-label={t('expires')} sx={{ mb: 1.5 }}>
              <ToggleButton value="30">{t('days30')}</ToggleButton>
              <ToggleButton value="90">{t('days90')}</ToggleButton>
              <ToggleButton value="365">{t('year1')}</ToggleButton>
              <ToggleButton value="">{t('never')}</ToggleButton>
            </ToggleButtonGroup>
            <TextField size="small" fullWidth type="date" label={t('validThrough')} value={validThrough} helperText={t('validThroughHint')}
              slotProps={{ inputLabel: { shrink: true } }}
              onChange={(e) => {
                setValidThrough(e.target.value)
                setPreset(e.target.value ? 'custom' : '')
              }} />
          </div>
        </Stack>
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2.5 }}>
        <Button variant="outlined" color="inherit" onClick={close} disabled={busy}>{t('cancel')}</Button>
        <Button type="submit" variant="contained" disabled={busy}>{t('createKey')}</Button>
      </DialogActions>
    </Dialog>
  )
}

/** The token just issued, shown until the page is left: the server keeps no copy of it. */
function CreatedKeyPanel({ created, keys }: { created: CreatedKey; keys: ApiKeys }) {
  const { t } = useI18n()
  return (
    <Section title={t('keyCreated', { name: created.name })}>
      <Stack spacing={2}>
        <Alert severity="warning">{t('copyNow')} {t('copyNowDetail')}</Alert>
        <CopyField value={created.token} label={created.name} testId="new-token" />
        <div>
          <Label>{t('tryIt')}</Label>
          <CodeBlock>{`curl -H "X-Api-Key: ${created.token}" "${keys.baseUrl}/api/v1/translations/${keys.defaultCulture}"`}</CodeBlock>
        </div>
        {keys.apiReferenceUrl && (
          <Typography color="text.secondary" sx={{ fontSize: '0.875rem' }}>
            {t('orPasteInto')} <Link href={keys.apiReferenceUrl}>{t('apiReference')}</Link>.
          </Typography>
        )}
      </Stack>
    </Section>
  )
}

const COLUMNS = 'minmax(0, 2fr) 110px minmax(0, 1fr) minmax(0, 1fr) minmax(0, 1fr) 190px'

export default function ApiKeysPage() {
  const { api } = useShell()
  const { t } = useI18n()
  const { data, error, reload } = useLoad(useCallback(() => api.post<ApiKeys>('ApiKeys'), [api]))
  const { confirm, dialog } = useConfirm()
  const [creating, setCreating] = useState(false)
  const [created, setCreated] = useState<CreatedKey | null>(null)
  const [message, setMessage] = useState<string[]>([])
  const [errors, setErrors] = useState<string[]>([])

  const change = async (run: () => Promise<unknown>, success: string) => {
    setMessage([])
    setErrors([])
    try {
      await run()
      setMessage([success])
    } catch (e) {
      setErrors(errorMessages(e, t))
    }
    await reload()
  }

  const setDisabled = (key: ApiKey) => confirm({
    title: key.status === 'disabled' ? t('enableKeyQuestion', { name: key.name }) : t('disableKeyQuestion', { name: key.name }),
    message: key.status === 'disabled' ? t('enableKeyText') : t('disableKeyText'),
    action: key.status === 'disabled' ? t('enable') : t('disable'),
    run: () => change(
      () => api.post('SetKeyDisabled', { id: key.id, disabled: key.status !== 'disabled' }),
      key.status === 'disabled' ? t('keyEnabled') : t('keyDisabled')),
  })

  const remove = (key: ApiKey) => confirm({
    title: t('deleteKeyQuestion', { name: key.name }),
    message: t('deleteKeyText'),
    action: t('deleteKey'),
    danger: true,
    run: () => change(() => api.post('DeleteKey', { id: key.id }), t('keyDeleted')),
  })

  const newKeyButton = <Button variant="contained" startIcon={<AddIcon />} onClick={() => setCreating(true)}>{t('newKey')}</Button>

  return (
    <>
      <PageHeader title={t('apiKeys')}>{data && data.keys.length > 0 && newKeyButton}</PageHeader>
      <PageBody>
        <Loaded data={data} error={error} retry={reload}>
          {(k) => (
            <>
              {!k.apiEnabled && <Alert severity="warning">{t('apiTurnedOff')} <code>Polyglot__Api__Enabled=false</code></Alert>}
              {created && <CreatedKeyPanel created={created} keys={k} />}
              <Messages severity="success" messages={message} onClose={() => setMessage([])} />
              <Messages severity="error" messages={errors} onClose={() => setErrors([])} />
              {k.demoKey && <DemoKeyPanel demo={k.demoKey} />}
              <Section flush>
                {k.keys.length === 0 ? <EmptyState title={t('noKeys')} text={t('noKeysYet')} action={newKeyButton} /> : (
                  <Box sx={listSx}>
                    <ListHead columns={COLUMNS} names={[t('key'), t('status'), t('created'), t('lastUsed'), t('expires'), '']} />
                    {k.keys.map((key) => (
                      <Box key={key.id} data-testid="key-row" sx={{ ...columnsSx(COLUMNS), ...cellNames(wideList), fontSize: '0.875rem' }}>
                        <Box sx={{ minWidth: 0 }}>
                          <Box sx={{ display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: 1 }}>
                            <Typography component="span" sx={{ fontWeight: 500, fontSize: 'inherit', overflowWrap: 'anywhere' }}>{key.name}</Typography>
                            {key.isDemo && <StatusTag>{t('demo')}</StatusTag>}
                          </Box>
                          <Typography component="code" color="textSecondary" sx={{ display: 'block', ...codeSx }}>{key.prefix}</Typography>
                        </Box>
                        <Box>{key.status === 'active' ? t('active') : <StatusTag level={key.status === 'expired' ? 'warning' : 'neutral'}>{t(key.status)}</StatusTag>}</Box>
                        <Box><span className="name">{t('created')}</span><Time value={key.createdAt} /></Box>
                        <Box><span className="name">{t('lastUsed')}</span><Time value={key.lastUsedAt} empty={t('never')} /></Box>
                        <Box><span className="name">{t('expires')}</span><Time value={key.expiresAt} empty={t('never')} /></Box>
                        <Stack direction="row" spacing={1} sx={{ [wideList]: { justifyContent: 'flex-end' } }}>
                          {!key.isDemo && (
                            <>
                              <Button variant="outlined" color="inherit" onClick={() => setDisabled(key)}>{key.status === 'disabled' ? t('enable') : t('disable')}</Button>
                              <Button variant="outlined" color="error" onClick={() => remove(key)}>{t('delete')}</Button>
                            </>
                          )}
                        </Stack>
                      </Box>
                    ))}
                  </Box>
                )}
              </Section>
              <NewKeyDialog open={creating} maxLength={k.maxNameLength} onClose={() => setCreating(false)}
                onCreated={async (key) => {
                  setMessage([])
                  setErrors([])
                  setCreated(key)
                  await reload()
                }} />
            </>
          )}
        </Loaded>
      </PageBody>
      {dialog}
    </>
  )
}
