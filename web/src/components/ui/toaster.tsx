import { ToastList } from "@/components/ui/toast-list"
import { useTranslation } from "@/hooks/useTranslation"

export function Toaster() {
  const { t } = useTranslation()
  return <ToastList closeLabel={t("COMMON_CLOSE")} />
}
