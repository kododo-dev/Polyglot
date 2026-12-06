import { useCallback, useState, type FormEvent } from 'react'
import { Box, Button, Link, MenuItem, Stack, TextField, Typography } from '@mui/material'
import { useLocation } from 'react-router-dom'
import { ApiError, EmptyState, ListHead, PageHeader, Section, StatusTag, columnsSx, listSx, useI18n, useShell, wideList } from '@kododo-dev/way-shell'
import type { Change, History, HistoryQuery } from '../api.ts'
import { Loaded, Messages, PageBody, Time } from '../shared.tsx'
import { errorMessages, useLoad } from '../hooks.ts'
import { useConfirm } from '../confirm.tsx'

const COLUMNS = 'minmax(0, 1fr) minmax(0, 2fr) 140px 120px 90px'

/** The name of a language, in the language of the panel; its code where the browser knows no name. */
function languageName(culture: string, language: string) {
  try {
    return new Intl.DisplayNames([language], { type: 'language' }).of(culture) ?? culture
  } catch {
    return culture
  }
}

const short = (value: string) => (value.length > 80 ? `${value.slice(0, 80)}...` : value)

/** The filters live in the address (`#/history/?key=...`), so a filtered view can be shared and survives a reload. */
function useQuery(): [HistoryQuery, (query: HistoryQuery) => void] {
  const { navigate, wayId } = useShell()
  const params = new URLSearchParams(useLocation().search)
  const query: HistoryQuery = {
    key: params.get('key') ?? undefined,
    culture: params.get('culture') ?? undefined,
    userId: params.get('user') ?? undefined,
    from: params.get('from') ?? undefined,
    to: params.get('to') ?? undefined,
    before: params.get('before') ? Number(params.get('before')) : undefined,
  }
  const set = (next: HistoryQuery) => {
    const search = new URLSearchParams()
    if (next.key) search.set('key', next.key)
    if (next.culture) search.set('culture', next.culture)
    if (next.userId) search.set('user', next.userId)
    if (next.from) search.set('from', next.from)
    if (next.to) search.set('to', next.to)
    if (next.before) search.set('before', String(next.before))
    const text = search.toString()
    navigate(wayId, text ? `?${text}` : '')
  }
  return [query, set]
}

function ChangeCell({ change }: { change: Change }) {
  const { t } = useI18n()
  const value = { display: 'block', whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' } as const
  // Told apart by the line through the old text, not only by the color.
  const removed = <Box component="del" sx={{ ...value, color: 'text.secondary' }}>{change.oldValue}</Box>
  const added = <Box component="span" sx={value}>{change.newValue}</Box>
  if (change.oldValue === null) return <Box><StatusTag>{t('added')}</StatusTag>{added}</Box>
  if (change.newValue === null) return <Box><StatusTag>{t('removed')}</StatusTag>{removed}</Box>
  return <Box>{removed}{added}</Box>
}

export default function HistoryPage() {
  const { api } = useShell()
  const { t, language } = useI18n()
  const name = (culture: string) => languageName(culture, language)
  const [query, setQuery] = useQuery()
  const queryKey = JSON.stringify(query)
  // Reloads when the query in the address changes.
  const load = useCallback(() => api.post<History>('History', JSON.parse(queryKey) as HistoryQuery), [api, queryKey])
  const { data, error, reload } = useLoad(load)
  const { confirm, dialog } = useConfirm()
  const [message, setMessage] = useState<string[]>([])
  const [errors, setErrors] = useState<string[]>([])
  const [draft, setDraft] = useState<HistoryQuery>(query)
  const [draftFor, setDraftFor] = useState(queryKey)
  // The fields follow the address when it changes from outside the form (a key link, Clear, the back button).
  if (draftFor !== queryKey) {
    setDraftFor(queryKey)
    setDraft(query)
  }

  const filtered = !!(query.key || query.culture || query.userId || query.from || query.to)
  const submit = (e: FormEvent) => {
    e.preventDefault()
    setQuery({ ...draft, before: undefined })
  }

  const undo = (change: Change) => confirm({
    title: t('undoQuestion'),
    message: change.oldValue === null
      ? t('undoAddedText', { key: change.key, culture: name(change.culture) })
      : t('undoText', { key: change.key, culture: name(change.culture), value: short(change.oldValue) }),
    action: t('undo'),
    run: async () => {
      setMessage([])
      setErrors([])
      try {
        await api.post('Undo', { id: change.id })
        setMessage([t('undone')])
        await reload()
      } catch (e) {
        // 409: the translation was changed again since; nothing was undone.
        setErrors(e instanceof ApiError && e.status === 409
          ? [t('undoChangedSince', { key: change.key, culture: name(change.culture) })]
          : errorMessages(e, t))
      }
    },
  })

  const field = { size: 'small', slotProps: { inputLabel: { shrink: true } } } as const
  // Shows "All" / "Anyone" when nothing is chosen; a select hides its empty option otherwise.
  const selectField = { size: 'small', slotProps: { inputLabel: { shrink: true }, select: { displayEmpty: true } } } as const

  return (
    <>
      <PageHeader title={t('history')} subtitle={t('historyLead')} />
      <PageBody>
        <Messages severity="success" messages={message} onClose={() => setMessage([])} />
        <Messages severity="error" messages={errors} onClose={() => setErrors([])} />
        <Loaded data={data} error={error} retry={reload}>
          {(h) => (
            <>
              <Box component="form" role="search" onSubmit={submit} sx={{ display: 'flex', flexWrap: 'wrap', gap: 1.5, alignItems: 'flex-end', pt: 1, '& .MuiOutlinedInput-root': { bgcolor: 'background.paper' } }}>
                <TextField {...field} label={t('key')} placeholder={t('partOfAKey')} value={draft.key ?? ''} autoComplete="off"
                  onChange={(e) => setDraft({ ...draft, key: e.target.value })} sx={{ flex: '2 1 200px' }} />
                <TextField {...selectField} select label={t('language')} value={draft.culture ?? ''}
                  onChange={(e) => setDraft({ ...draft, culture: e.target.value })} sx={{ flex: '1 1 130px' }}>
                  <MenuItem value="">{t('all')}</MenuItem>
                  {h.cultures.map((c) => <MenuItem key={c} value={c}>{name(c)}</MenuItem>)}
                </TextField>
                <TextField {...selectField} select label={t('changedBy')} value={draft.userId ?? ''}
                  onChange={(e) => setDraft({ ...draft, userId: e.target.value })} sx={{ flex: '1 1 130px' }}>
                  <MenuItem value="">{t('anyone')}</MenuItem>
                  {h.users.map((u) => <MenuItem key={u.id} value={u.id}>{u.name}</MenuItem>)}
                </TextField>
                <TextField {...field} type="date" label={t('fromUtc')} value={draft.from ?? ''}
                  onChange={(e) => setDraft({ ...draft, from: e.target.value })} sx={{ flex: '1 1 130px' }} />
                <TextField {...field} type="date" label={t('toUtc')} value={draft.to ?? ''}
                  onChange={(e) => setDraft({ ...draft, to: e.target.value })} sx={{ flex: '1 1 130px' }} />
                <Stack direction="row" spacing={1}>
                  <Button type="submit" variant="outlined" color="inherit">{t('filter')}</Button>
                  {filtered && <Button color="inherit" onClick={() => setQuery({})}>{t('clear')}</Button>}
                </Stack>
              </Box>

              <Section flush>
                {h.changes.length === 0 ? (
                  filtered
                    ? <EmptyState title={t('noMatchingChanges')} action={<Button variant="outlined" color="inherit" onClick={() => setQuery({})}>{t('clear')}</Button>} />
                    : <EmptyState title={t('noChangesYet')} text={t('noChangesText')} />
                ) : (
                  <Box sx={listSx}>
                    <ListHead columns={COLUMNS} names={[t('translation'), t('change'), t('by'), t('when'), '']} />
                    {h.changes.map((c) => (
                      <Box key={c.id} data-testid="change" sx={{ ...columnsSx(COLUMNS), fontSize: '0.875rem' }}>
                        <Box sx={{ minWidth: 0 }}>
                          <Link component="button" type="button" underline="hover" color="inherit" sx={{ fontWeight: 500, fontSize: 'inherit', textAlign: 'left', overflowWrap: 'anywhere' }}
                            onClick={() => setQuery({ key: c.key })}>{c.key}</Link>
                          <Typography color="textSecondary" sx={{ fontSize: '0.8125rem' }}>{name(c.culture)}</Typography>
                        </Box>
                        <ChangeCell change={c} />
                        <Box sx={{ overflowWrap: 'anywhere' }}>{c.userName}</Box>
                        <Box sx={{ color: 'text.secondary' }}><Time value={c.changedAt} /></Box>
                        <Box sx={{ [wideList]: { textAlign: 'right' } }}><Button variant="outlined" color="inherit" onClick={() => undo(c)}>{t('undo')}</Button></Box>
                      </Box>
                    ))}
                  </Box>
                )}
              </Section>

              {(query.before !== undefined || h.olderThan !== null) && (
                <Stack direction="row" spacing={1} sx={{ justifyContent: 'center' }}>
                  {query.before !== undefined && <Button variant="outlined" color="inherit" onClick={() => setQuery({ ...query, before: undefined })}>{t('newest')}</Button>}
                  {h.olderThan !== null && <Button variant="outlined" color="inherit" onClick={() => setQuery({ ...query, before: h.olderThan! })}>{t('olderChanges')}</Button>}
                </Stack>
              )}
            </>
          )}
        </Loaded>
      </PageBody>
      {dialog}
    </>
  )
}
