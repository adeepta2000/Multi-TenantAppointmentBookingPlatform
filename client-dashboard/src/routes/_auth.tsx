import { createFileRoute, Outlet } from '@tanstack/react-router'
import { SlotlyWordmark } from '@/components/ui/logo'

/** Signed-out screens: sign-in, forgot and reset password, accept invitation. */
export const Route = createFileRoute('/_auth')({
  component: AuthLayout,
})

function AuthLayout() {
  return (
    <div className="grid min-h-dvh lg:grid-cols-[1fr_minmax(0,560px)]">
      <aside className="relative hidden overflow-hidden bg-sidebar p-12 lg:flex lg:flex-col lg:justify-between">
        <SlotlyWordmark onDark />
        <div className="max-w-md">
          <p className="font-display text-30 font-bold text-sidebar-ink">Run the whole day from one calendar.</p>
          <p className="mt-3 text-16 text-sidebar-text">
            Bookings, reminders, staff schedules and customers for salons, clinics, tutors and consultants.
          </p>
        </div>
        <p className="text-13 text-sidebar-text">© Slotly</p>
        <div aria-hidden className="pointer-events-none absolute -right-24 -bottom-24 size-96 rounded-pill bg-primary opacity-60 blur-3xl" />
      </aside>
      <main className="flex flex-col px-6 py-10 sm:px-12">
        <div className="lg:hidden">
          <SlotlyWordmark />
        </div>
        <div className="mx-auto flex w-full max-w-sm flex-1 flex-col justify-center py-10">
          <Outlet />
        </div>
      </main>
    </div>
  )
}
