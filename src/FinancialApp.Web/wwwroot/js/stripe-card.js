// Payment Element da Stripe (ADR-015). O número do cartão e o CVV ficam no iframe da Stripe:
// esta página só recebe o id do PaymentMethod (pm_...), que segue para o servidor.
// Versão nomeada documentada pela Stripe. NEEDS VALIDATION: conferir a versão vigente ao homologar.
const STRIPE_JS = "https://js.stripe.com/dahlia/stripe.js";
const mounted = new Map();

function loadStripeJs() {
    if (window.Stripe) {
        return Promise.resolve();
    }
    return new Promise((resolve, reject) => {
        const script = document.createElement("script");
        script.src = STRIPE_JS;
        script.onload = () => resolve();
        script.onerror = () => reject(new Error("Não foi possível carregar o Stripe.js."));
        document.head.appendChild(script);
    });
}

export async function mount(containerId, publishableKey) {
    await loadStripeJs();
    const stripe = window.Stripe(publishableKey, { locale: "pt-BR" });
    const elements = stripe.elements({
        mode: "setup",
        currency: "brl",
        paymentMethodCreation: "manual",
        paymentMethodTypes: ["card"],
        appearance: { theme: "stripe", variables: { colorPrimary: "#0e6b5c", borderRadius: "8px" } },
    });
    const element = elements.create("payment", { layout: "tabs" });
    element.mount("#" + containerId);
    mounted.set(containerId, { stripe, elements, element });
}

export async function createPaymentMethod(containerId) {
    const entry = mounted.get(containerId);
    if (!entry) {
        return { error: "O formulário do cartão ainda não carregou." };
    }
    const submitted = await entry.elements.submit();
    if (submitted.error) {
        return { error: submitted.error.message };
    }
    const result = await entry.stripe.createPaymentMethod({ elements: entry.elements });
    return result.error ? { error: result.error.message } : { id: result.paymentMethod.id };
}

export function unmount(containerId) {
    const entry = mounted.get(containerId);
    if (entry) {
        entry.element.destroy();
        mounted.delete(containerId);
    }
}
