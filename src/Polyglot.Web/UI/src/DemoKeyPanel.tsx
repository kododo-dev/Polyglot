import { Button, Stack, Typography } from '@mui/material'
import { Section, StatusTag, useI18n } from '@kododo-dev/way-shell'
import type { DemoKey } from './api.ts'
import { CodeBlock, CopyField, Label } from './shared.tsx'

/** The demo's key is public, so it can be shown, unlike any real one. */
export function DemoKeyPanel({ demo }: { demo: DemoKey }) {
  const { t } = useI18n()
  return (
    <Section title={t('tryTheApi')} actions={<StatusTag>{t('demoKey')}</StatusTag>}>
      <Stack spacing={2}>
        <Typography color="text.secondary" sx={{ fontSize: '0.875rem' }}>{t('demoKeyLead')}</Typography>
        <CopyField value={demo.token} label={t('demoKey')} testId="demo-token" />
        <div>
          <Label>{t('languages')}</Label>
          <CodeBlock>{`curl -H "X-Api-Key: ${demo.token}" "${demo.baseUrl}/api/v1/cultures"`}</CodeBlock>
        </div>
        <div>
          <Label>{t('checkoutOnly')}</Label>
          <CodeBlock>{`curl -H "X-Api-Key: ${demo.token}" "${demo.baseUrl}/api/v1/translations/${demo.culture}?namespace=Checkout"`}</CodeBlock>
        </div>
        {demo.apiReferenceUrl && (
          <div>
            <Button variant="outlined" href={demo.apiReferenceUrl} color="inherit">{t('sendFromReference')}</Button>
          </div>
        )}
      </Stack>
    </Section>
  )
}
