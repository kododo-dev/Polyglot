import { useCallback } from 'react'
import { Box, Button, Link, Stack, Typography } from '@mui/material'
import { PageHeader, Section, useI18n, useShell } from '@kododo-dev/way-shell'
import type { Overview } from '../api.ts'
import { DemoKeyPanel } from '../DemoKeyPanel.tsx'
import { Loaded, PageBody } from '../shared.tsx'
import { useLoad } from '../hooks.ts'

function Tile({ way, label, value, note, testId }: { way: string; label: string; value: number; note: string; testId: string }) {
  const { navigate, href } = useShell()
  return (
    <Link
      href={href(way) ?? undefined}
      underline="none"
      color="inherit"
      data-testid={testId}
      onClick={(e) => {
        if (e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return
        e.preventDefault()
        navigate(way)
      }}
      sx={{ display: 'block', px: 2.5, py: 2, border: 1, borderColor: 'divider', borderRadius: '10px', bgcolor: 'background.paper', '&:hover': { borderColor: 'text.secondary' } }}
    >
      <Typography color="textSecondary" sx={{ fontSize: '0.8125rem' }}>{label}</Typography>
      <Typography sx={{ fontSize: '1.625rem', fontWeight: 600, lineHeight: 1.3 }}>{value}</Typography>
      <Typography color="textSecondary" sx={{ fontSize: '0.8125rem' }}>{note}</Typography>
    </Link>
  )
}

export default function OverviewPage() {
  const { api, navigate } = useShell()
  const { t } = useI18n()
  const { data, error, reload } = useLoad(useCallback(() => api.post<Overview>('Overview'), [api]))
  const openEditor = () => navigate('translations')

  return (
    <>
      <PageHeader title={t('overview')}>
        <Button variant="contained" onClick={openEditor}>{t('openEditor')}</Button>
      </PageHeader>
      <PageBody>
        <Loaded data={data} error={error} retry={reload}>
          {(o) => (
            <>
              <Box sx={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(210px, 1fr))', gap: 2 }}>
                <Tile
                  testId="tile-languages"
                  label={t('languages')}
                  value={o.cultures.length}
                  note={t('languagesNote', { cultures: o.cultures.join(', '), default: o.defaultCulture })}
                  way="translations"
                />
                <Tile
                  testId="tile-users"
                  label={t('users')}
                  value={o.userCount}
                  note={o.disabledUserCount === 0 ? t('allEnabled') : t('someDisabled', { count: o.disabledUserCount })}
                  way="users"
                />
                <Tile
                  testId="tile-keys"
                  label={t('apiKeys')}
                  value={o.activeKeyCount}
                  note={!o.apiEnabled ? t('apiOff') : o.keyCount === 0 ? t('noneYet') : t('activeOf', { count: o.keyCount })}
                  way="api-keys"
                />
              </Box>

              <Section title={t('gettingTranslations')}>
                <Typography color="text.secondary" sx={{ fontSize: '0.875rem', maxWidth: '70ch' }}>{t('gettingTranslationsLead')}</Typography>
                <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: 'wrap', mt: 2 }}>
                  <Button variant="outlined" color="inherit" onClick={() => navigate('api-keys')}>{t('manageKeys')}</Button>
                  {o.apiReferenceUrl && <Button variant="outlined" color="inherit" href={o.apiReferenceUrl}>{t('tryInReference')}</Button>}
                  {o.openApiUrl && <Button variant="outlined" color="inherit" href={o.openApiUrl}>{t('openApiDocument')}</Button>}
                </Stack>
              </Section>

              {o.demoKey && <DemoKeyPanel demo={o.demoKey} />}
            </>
          )}
        </Loaded>
      </PageBody>
    </>
  )
}
