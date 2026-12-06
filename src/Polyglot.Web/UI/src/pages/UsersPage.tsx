import { useCallback, useState, type FormEvent } from 'react'
import {
  Alert, Box, Button, Dialog, DialogActions, DialogContent, DialogTitle, FormControlLabel, MenuItem, Radio,
  RadioGroup, Select, Stack, TextField, Typography,
} from '@mui/material'
import AddIcon from '@mui/icons-material/Add'
import { ListHead, PageHeader, Section, StatusTag, columnsSx, listSx, useI18n, useShell, wideList } from '@kododo-dev/way-shell'
import type { User, UserRole, Users } from '../api.ts'
import { Loaded, Messages, PageBody } from '../shared.tsx'
import { errorMessages, useLoad } from '../hooks.ts'
import { useConfirm } from '../confirm.tsx'

const COLUMNS = 'minmax(0, 2fr) minmax(0, 1fr) minmax(0, 1fr) 270px'
const ROLES: UserRole[] = ['None', 'Editor', 'Admin']

function useRoleName() {
  const { t } = useI18n()
  return (role: UserRole) => (role === 'None' ? t('noAccess') : t(`role${role}`))
}

function AddUserDialog({ open, minLength, onClose, onCreated }: {
  open: boolean
  minLength: number
  onClose(): void
  onCreated(username: string): Promise<void>
}) {
  const { api } = useShell()
  const { t } = useI18n()
  const empty = { username: '', displayName: '', password: '', role: 'Editor' as UserRole }
  const [input, setInput] = useState(empty)
  const [errors, setErrors] = useState<string[]>([])
  const [busy, setBusy] = useState(false)

  const close = () => {
    setInput(empty)
    setErrors([])
    onClose()
  }
  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true)
    try {
      await api.post('CreateUser', input)
      const username = input.username.trim()
      close()
      await onCreated(username)
    } catch (err) {
      setErrors(errorMessages(err, t))
    } finally {
      setBusy(false)
    }
  }

  return (
    <Dialog open={open} onClose={close} maxWidth="xs" fullWidth slotProps={{ paper: { component: 'form', onSubmit: submit } }}>
      <DialogTitle sx={{ fontSize: '1.125rem', fontWeight: 600 }}>{t('addUser')}</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          <Messages severity="error" messages={errors} />
          <TextField size="small" label={t('username')} required autoFocus autoComplete="off" value={input.username}
            onChange={(e) => setInput({ ...input, username: e.target.value })} />
          <TextField size="small" label={t('displayName')} autoComplete="off" value={input.displayName} helperText={t('displayNameHint')}
            onChange={(e) => setInput({ ...input, displayName: e.target.value })} />
          <TextField size="small" label={t('password')} type="password" required autoComplete="new-password" value={input.password}
            helperText={t('newUserPasswordHint', { count: minLength })} slotProps={{ htmlInput: { minLength } }}
            onChange={(e) => setInput({ ...input, password: e.target.value })} />
          <RadioGroup row aria-label={t('role')} value={input.role} onChange={(e) => setInput({ ...input, role: e.target.value as UserRole })}>
            <FormControlLabel value="Editor" control={<Radio size="small" />} label={t('roleEditor')} />
            <FormControlLabel value="Admin" control={<Radio size="small" />} label={t('roleAdmin')} />
          </RadioGroup>
        </Stack>
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2.5 }}>
        <Button variant="outlined" color="inherit" onClick={close} disabled={busy}>{t('cancel')}</Button>
        <Button type="submit" variant="contained" disabled={busy}>{t('createUser')}</Button>
      </DialogActions>
    </Dialog>
  )
}

function ResetPasswordDialog({ user, minLength, onClose, onDone }: {
  user: User | null
  minLength: number
  onClose(): void
  onDone(): void
}) {
  const { api } = useShell()
  const { t } = useI18n()
  const [password, setPassword] = useState('')
  const [errors, setErrors] = useState<string[]>([])
  const [busy, setBusy] = useState(false)

  const close = () => {
    setPassword('')
    setErrors([])
    onClose()
  }
  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (!user) return
    setBusy(true)
    try {
      await api.post('ResetPassword', { id: user.id, newPassword: password })
      close()
      onDone()
    } catch (err) {
      setErrors(errorMessages(err, t))
    } finally {
      setBusy(false)
    }
  }

  return (
    <Dialog open={!!user} onClose={close} maxWidth="xs" fullWidth slotProps={{ paper: { component: 'form', onSubmit: submit } }}>
      <DialogTitle sx={{ fontSize: '1.125rem', fontWeight: 600 }}>{t('resetPassword')}</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          <Typography sx={{ fontSize: '0.875rem', color: 'text.secondary' }}>{t('resetPasswordLead', { username: user?.username ?? '' })}</Typography>
          <Messages severity="error" messages={errors} />
          <TextField size="small" label={t('newPassword')} type="password" required autoFocus autoComplete="new-password" value={password}
            helperText={t('passwordHint', { count: minLength })} slotProps={{ htmlInput: { minLength } }}
            onChange={(e) => setPassword(e.target.value)} />
        </Stack>
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2.5 }}>
        <Button variant="outlined" color="inherit" onClick={close} disabled={busy}>{t('cancel')}</Button>
        <Button type="submit" variant="contained" disabled={busy}>{t('resetPassword')}</Button>
      </DialogActions>
    </Dialog>
  )
}

export default function UsersPage() {
  const { api } = useShell()
  const { t } = useI18n()
  const roleName = useRoleName()
  const { data, error, reload } = useLoad(useCallback(() => api.post<Users>('Users'), [api]))
  const { confirm, dialog } = useConfirm()
  const [adding, setAdding] = useState(false)
  const [resetting, setResetting] = useState<User | null>(null)
  const [message, setMessage] = useState<string[]>([])
  const [errors, setErrors] = useState<string[]>([])

  /** Runs a change, then shows its outcome and the users as they are now. */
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

  const setRole = (user: User, role: UserRole) => confirm({
    title: t('changeRoleQuestion', { username: user.username, role: roleName(role) }),
    action: t('changeRole'),
    run: () => change(() => api.post('SetRole', { id: user.id, role }), t('roleUpdated')),
  })

  const setDisabled = (user: User) => confirm({
    title: user.isDisabled ? t('enableUserQuestion', { username: user.username }) : t('disableUserQuestion', { username: user.username }),
    message: user.isDisabled ? t('enableUserText') : t('disableUserText'),
    action: user.isDisabled ? t('enable') : t('disable'),
    danger: !user.isDisabled,
    run: () => change(
      () => api.post('SetDisabled', { id: user.id, disabled: !user.isDisabled }),
      user.isDisabled ? t('userEnabled') : t('userDisabled')),
  })

  return (
    <>
      <PageHeader title={t('users')} subtitle={t('usersLead')}>
        {data && !data.readOnly && (
          <Button variant="contained" startIcon={<AddIcon />} onClick={() => setAdding(true)}>{t('addUser')}</Button>
        )}
      </PageHeader>
      <PageBody>
        <Messages severity="success" messages={message} onClose={() => setMessage([])} />
        <Messages severity="error" messages={errors} onClose={() => setErrors([])} />
        <Loaded data={data} error={error} retry={reload}>
          {(u) => (
            <>
              {u.readOnly && <Alert severity="info">{t('usersReadOnly')}</Alert>}
              <Section flush>
                <Box sx={listSx}>
                  <ListHead columns={COLUMNS} names={[t('user'), t('role'), t('status'), '']} />
                  {u.users.map((user) => {
                    const isSelf = user.id === u.currentUserId
                    // Their own row and, in the demo, every row show the state without the controls.
                    const locked = isSelf || u.readOnly
                    const hasDisplayName = !!user.displayName.trim() && user.displayName !== user.username
                    const details = [hasDisplayName ? user.username : null, user.isExternal ? t('singleSignOn') : null].filter(Boolean)
                    return (
                      <Box key={user.id} data-testid="user-row" sx={{ ...columnsSx(COLUMNS), rowGap: 1, fontSize: '0.875rem' }}>
                        <Box sx={{ minWidth: 0, overflowWrap: 'anywhere' }}>
                          <Box sx={{ display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: 1 }}>
                            <Typography component="span" sx={{ fontWeight: 500, fontSize: 'inherit' }}>{hasDisplayName ? user.displayName : user.username}</Typography>
                            {isSelf && <StatusTag>{t('you')}</StatusTag>}
                          </Box>
                          {details.length > 0 && <Typography color="textSecondary" sx={{ fontSize: '0.8125rem' }}>{details.join(' · ')}</Typography>}
                        </Box>
                        <Box>
                          {locked ? roleName(user.role) : (
                            <Select size="small" value={user.role} onChange={(e) => setRole(user, e.target.value as UserRole)}
                              inputProps={{ 'aria-label': t('roleOf', { username: user.username }) }} sx={{ width: '100%', maxWidth: 180, fontSize: '0.875rem' }}>
                              {ROLES.map((r) => <MenuItem key={r} value={r}>{roleName(r)}</MenuItem>)}
                            </Select>
                          )}
                        </Box>
                        <Box>
                          {user.isDisabled ? <StatusTag>{t('disabled')}</StatusTag>
                            : user.role === 'None' ? <StatusTag level="warning">{t('noAccessStatus')}</StatusTag> : t('active')}
                        </Box>
                        <Stack direction="row" useFlexGap spacing={1} sx={{ flexWrap: 'wrap', [wideList]: { justifyContent: 'flex-end' } }}>
                          {user.hasPassword && !u.readOnly && (
                            <Button variant="outlined" color="inherit" onClick={() => setResetting(user)}>{t('resetPassword')}</Button>
                          )}
                          {!locked && (
                            <Button variant="outlined" color={user.isDisabled ? 'inherit' : 'error'} onClick={() => setDisabled(user)}>
                              {user.isDisabled ? t('enable') : t('disable')}
                            </Button>
                          )}
                        </Stack>
                      </Box>
                    )
                  })}
                </Box>
              </Section>
              <AddUserDialog open={adding} minLength={u.minPasswordLength} onClose={() => setAdding(false)}
                onCreated={(username) => change(async () => {}, t('userCreated', { username }))} />
              <ResetPasswordDialog user={resetting} minLength={u.minPasswordLength} onClose={() => setResetting(null)}
                onDone={() => setMessage([t('passwordReset')])} />
            </>
          )}
        </Loaded>
      </PageBody>
      {dialog}
    </>
  )
}
