import { useLayoutEffect, useRef, useState, type ReactNode } from 'react'
import { X } from 'lucide-react'
import { ApiError } from '@/lib/api/client'
import { Button } from './button'
import { Alert } from './feedback'

/**
 * A modal on the native <dialog>: the browser traps focus, closes on Esc and makes the page behind it
 * inert. Mount it to open it, unmount it to close it, so its form always starts fresh.
 */
export function Dialog({ title, onClose, children }: { title: string; onClose: () => void; children: ReactNode }) {
  const ref = useRef<HTMLDialogElement>(null)

  useLayoutEffect(() => {
    const dialog = ref.current!
    dialog.showModal()
    return () => dialog.close() // before the element goes, so focus returns to what opened it
  }, [])

  return (
    <dialog
      ref={ref}
      aria-label={title}
      onCancel={(e) => {
        e.preventDefault()
        onClose()
      }}
      className="m-auto max-h-[calc(100dvh-4rem)] w-full max-w-lg overflow-y-auto rounded-card bg-surface p-6 text-ink shadow-hero backdrop:bg-ink/50"
    >
      <div className="mb-5 flex items-start justify-between gap-4">
        <h2 className="font-display text-20 font-semibold">{title}</h2>
        <button type="button" onClick={onClose} aria-label="Close" className="-mt-1 -mr-1 grid size-9 shrink-0 place-items-center rounded-control text-ink-muted hover:bg-violet-soft hover:text-ink">
          <X className="size-5" aria-hidden />
        </button>
      </div>
      {children}
    </dialog>
  )
}

/** A form in a dialog: closes itself when the save succeeds, and shows the API's reason when it does not. */
export function FormDialog({
  title,
  submitLabel,
  onSubmit,
  onClose,
  disabled,
  children,
}: {
  title: string
  submitLabel: string
  /** Return false to keep the dialog open without an error (the form shows its own). */
  onSubmit: () => Promise<unknown>
  onClose: () => void
  disabled?: boolean
  children: ReactNode
}) {
  const { run, busy, error } = useDialogAction(onSubmit, onClose)
  return (
    <Dialog title={title} onClose={onClose}>
      <form
        noValidate
        onSubmit={(e) => {
          e.preventDefault()
          void run()
        }}
      >
        <div className="flex flex-col gap-4">
          {children}
          {error && <Alert tone="error">{error}</Alert>}
        </div>
        <div className="mt-6 flex justify-end gap-2">
          <Button variant="ghost" onClick={onClose}>
            Cancel
          </Button>
          <Button type="submit" loading={busy} disabled={disabled}>
            {submitLabel}
          </Button>
        </div>
      </form>
    </Dialog>
  )
}

/** Asks before a destructive action. The body states the consequence, never "Are you sure?" (§4.6). */
export function ConfirmDialog({
  title,
  children,
  confirmLabel,
  cancelLabel = 'Cancel',
  onConfirm,
  onClose,
}: {
  title: string
  children: ReactNode
  confirmLabel: string
  cancelLabel?: string
  onConfirm: () => Promise<unknown>
  onClose: () => void
}) {
  const { run, busy, error } = useDialogAction(onConfirm, onClose)
  return (
    <Dialog title={title} onClose={onClose}>
      <div className="flex flex-col gap-4 text-14 text-ink-muted">
        <div>{children}</div>
        {error && <Alert tone="error">{error}</Alert>}
      </div>
      <div className="mt-6 flex justify-end gap-2">
        <Button variant="ghost" onClick={onClose}>
          {cancelLabel}
        </Button>
        <Button variant="danger" loading={busy} onClick={() => void run()}>
          {confirmLabel}
        </Button>
      </div>
    </Dialog>
  )
}

function useDialogAction(action: () => Promise<unknown>, onDone: () => void) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function run() {
    setBusy(true)
    setError(null)
    try {
      if ((await action()) !== false) onDone()
    } catch (err) {
      setError(err instanceof ApiError ? err.userMessage : 'Saving failed. Please try again.')
    } finally {
      setBusy(false)
    }
  }

  return { run, busy, error }
}
