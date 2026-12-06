import { useState } from 'react'
import { ConfirmDialog } from '@kododo-dev/way-shell'

export interface Confirmation {
  /** The question. */
  title: string
  /** What happens. */
  message?: string
  action: string
  danger?: boolean
  run(): Promise<void>
}

/** Asks before an action that changes or removes something; `confirm` opens it. */
export function useConfirm() {
  // Kept while the dialog closes, so its text does not disappear first.
  const [pending, setPending] = useState<Confirmation | null>(null)
  const [open, setOpen] = useState(false)
  const [busy, setBusy] = useState(false)
  const ok = async () => {
    if (!pending) return
    setBusy(true)
    try {
      await pending.run()
    } finally {
      setBusy(false)
      setOpen(false)
    }
  }
  const dialog = (
    <ConfirmDialog open={open} title={pending?.title ?? ''} confirm={pending?.action ?? ''} danger={pending?.danger} disabled={busy}
      onConfirm={() => void ok()} onClose={() => { if (!busy) setOpen(false) }}>
      {pending?.message}
    </ConfirmDialog>
  )
  const confirm = (confirmation: Confirmation) => {
    setPending(confirmation)
    setOpen(true)
  }
  return { confirm, dialog }
}
